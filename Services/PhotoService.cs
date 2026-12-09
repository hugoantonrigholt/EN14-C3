using Microsoft.EntityFrameworkCore;
using Mikos_Lab.Data;
using Mikos_Lab.DTOs;
using Mikos_Lab.Models;

namespace Mikos_Lab.Services;

public enum TakePhotoStatus { Ok, SampleNotFound, LensNotFound, CameraFailed }

public record TakePhotoResult(TakePhotoStatus Status, PhotoDto? Photo = null, string? Message = null);

// The "take a photo" logic, in one place. Both the API (POST /api/photos/take)
// and the Scan page's button use it.
public class PhotoService
{
    private readonly MikoContext _db;
    private readonly PiPhotoSource _pi;
    private readonly TestFolderPhotoSource _testFolder;
    private readonly IMlClient _ml;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<PhotoService> _logger;

    public PhotoService(
        MikoContext db, PiPhotoSource pi, TestFolderPhotoSource testFolder, IMlClient ml,
        IWebHostEnvironment env, ILogger<PhotoService> logger)
    {
        _db = db;
        _pi = pi;
        _testFolder = testFolder;
        _ml = ml;
        _env = env;
        _logger = logger;
    }

    // testPhoto = true: no microscope connected, take a picture from the TestPhotos folder instead.
    // The Scan page sets it; there is no silent fallback, so a real photo never turns into a test photo by itself.
    public async Task<TakePhotoResult> TakeAsync(
        int userId, int sampleId, int lensId, bool testPhoto = false, CancellationToken ct = default)
    {
        // the sample must belong to the signed-in user, and the lens must exist
        var sample = await _db.Samples
            .Include(s => s.Dataset).ThenInclude(d => d.BaseModel)
            .FirstOrDefaultAsync(s => s.SampleId == sampleId && s.Dataset.UserId == userId, ct);
        if (sample == null) return new TakePhotoResult(TakePhotoStatus.SampleNotFound);

        var lens = await _db.Lenses.FirstOrDefaultAsync(l => l.LensId == lensId, ct);
        if (lens == null) return new TakePhotoResult(TakePhotoStatus.LensNotFound);

        // 1. get the photo, from the Pi or from the test folder
        IPhotoSource source = testPhoto ? _testFolder : _pi;
        (byte[] Bytes, string Extension, double Sharpness) photo;
        try
        {
            photo = await source.TakePhotoAsync(ct);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return new TakePhotoResult(TakePhotoStatus.CameraFailed, null, "Could not get a photo: " + ex.Message);
        }

        // 2. save the file in wwwroot/photos
        var fileName = Guid.NewGuid() + photo.Extension;
        var folder = Path.Combine(_env.ContentRootPath, "wwwroot", "photos");
        Directory.CreateDirectory(folder);
        var fullPath = Path.Combine(folder, fileName);
        await File.WriteAllBytesAsync(fullPath, photo.Bytes, ct);

        var row = new Photo
        {
            SampleId = sampleId,
            LensId = lensId,
            PhotoFile = fileName,
            Sharpness = photo.Sharpness, // measured on the Pi, 0 in test mode
            TakenAt = DateTime.UtcNow
        };

        // 3. send the photo to Ander's /find-cells
        FindCellsResponse? analysis = null;
        try
        {
            analysis = await _ml.FindCellsAsync(fullPath, lens.UmPerPx, markedImage: true, ct: ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
                                      or InvalidOperationException or System.Text.Json.JsonException)
        {
            // the photo is still saved; it just has no cells yet
            _logger.LogWarning(ex, "ML service call failed for photo {File}", fileName);
        }

        // 4. turn the answer into Cell rows (found by the model, not by the student),
        // plus one Measurement with a Prediction per cell: that is what Measure and Home show
        if (analysis != null)
        {
            var measurement = new Measurement
            {
                SampleId = sampleId,
                ModelVersion = await GetBaseVersionAsync(sample.Dataset, ct),
                MeasuredAt = DateTime.UtcNow
            };

            // ignore upper/lower case: the ML service sends "granule", the label is "Granule"
            var labelIds = await _db.Labels.ToDictionaryAsync(l => l.Name, l => l.LabelId, StringComparer.OrdinalIgnoreCase, ct);
            foreach (var c in analysis.Cells)
            {
                if (!labelIds.TryGetValue(c.Label, out var labelId))
                {
                    _logger.LogWarning("ML service sent an unknown label '{Label}', cell skipped", c.Label);
                    continue;
                }
                var cell = new Cell
                {
                    X = c.X,
                    Y = c.Y,
                    Radius = c.Radius,
                    FoundBy = FoundBy.Model,
                    LabelId = labelId // LabelledAt stays empty: no student has checked it yet
                };
                row.Cells.Add(cell);
                // linked by object, not by id: the ids only exist after the save below
                measurement.Predictions.Add(new Prediction { Cell = cell, LabelId = labelId, Confidence = c.Confidence });
            }

            _db.Measurements.Add(measurement);
        }

        // 4b. save the picture with the boxes (made by the ML service) in wwwroot/photos/marked.
        // It gets the same name as the photo, so the address can be worked out from the photo's file name.
        string? markedUrl = null;
        if (!string.IsNullOrEmpty(analysis?.MarkedImage))
        {
            try
            {
                var markedFolder = Path.Combine(folder, "marked");
                Directory.CreateDirectory(markedFolder);
                var markedName = "marked_" + Path.GetFileNameWithoutExtension(fileName) + ".png";
                await File.WriteAllBytesAsync(
                    Path.Combine(markedFolder, markedName), Convert.FromBase64String(analysis!.MarkedImage!), ct);
                markedUrl = "/photos/marked/" + markedName;
            }
            catch (FormatException ex)
            {
                _logger.LogWarning(ex, "The marked picture from the ML service was not valid base64");
            }
        }

        // 5. one save: the photo, its cells and the measurement together
        _db.Photos.Add(row);
        await _db.SaveChangesAsync(ct);

        var url = "/photos/" + fileName;
        var dto = new PhotoDto(
            row.PhotoId, row.SampleId, url, row.Sharpness, row.TakenAt,
            Analysed: analysis != null,
            Cells: analysis?.Cells ?? new List<FoundCellDto>(),
            Counts: analysis?.Counts,
            MarkedPhotoUrl: markedUrl);
        return new TakePhotoResult(TakePhotoStatus.Ok, dto);
    }

    // a Measurement needs a ModelVersion, and a version belongs to a dataset.
    // before any training, a dataset uses its base model as it is: that is version 0
    private async Task<ModelVersion> GetBaseVersionAsync(Dataset dataset, CancellationToken ct)
    {
        var version = await _db.ModelVersions
            .FirstOrDefaultAsync(v => v.DatasetId == dataset.DatasetId && v.VersionNo == 0, ct);
        if (version != null) return version;

        version = new ModelVersion
        {
            DatasetId = dataset.DatasetId,
            VersionNo = 0,
            ModelFile = dataset.BaseModel.ModelFile,
            LabelsUsed = 0,
            TrainedAt = DateTime.UtcNow
        };
        _db.ModelVersions.Add(version); // saved with the photo, in step 5
        return version;
    }
}
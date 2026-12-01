using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Mikos_Lab.Data;
using Mikos_Lab.Services;
using Mikos_Lab.ViewModels;

namespace Mikos_Lab.Controllers;

public class ScanController : AppController
{
    private readonly MikoContext _db;
    private readonly PhotoService _photos;
    private readonly PiUpdater _piUpdater;
    private readonly IConfiguration _config;

    public ScanController(MikoContext db, PhotoService photos, PiUpdater piUpdater, IConfiguration config)
    {
        _db = db;
        _photos = photos;
        _piUpdater = piUpdater;
        _config = config;
    }

    // /Scan            -> the newest sample of the user
    // /Scan?sampleId=3 -> that sample
    [HttpGet]
    public async Task<IActionResult> Index(int? sampleId)
    {
        var userId = UserId;
        var model = new ScanViewModel();

        // the browser talks to the Pi itself (live view, sharpness, lock). The page finds out
        // by itself if Miko is connected, so there is no setting to change per laptop
        model.CameraUrl = (_config["Camera:PiBaseUrl"] ?? "").TrimEnd('/');
        model.StreamUrl = model.CameraUrl + (_config["Camera:StreamPath"] ?? "/stream");
        model.PiCodeVersion = _piUpdater.LocalVersion();

        model.Lenses = await _db.Lenses
            .OrderBy(l => l.Magnification)
            .Select(l => new LensOption(l.LensId, l.Name, l.Magnification))
            .ToListAsync();

        var samples = _db.Samples.Include(s => s.Dataset).Where(s => s.Dataset.UserId == userId);
        var sample = sampleId != null
            ? await samples.FirstOrDefaultAsync(s => s.SampleId == sampleId)
            : await samples.OrderByDescending(s => s.SampleId).FirstOrDefaultAsync();
        if (sample == null) return View(model);   // HasSample stays false

        model.HasSample = true;
        model.SampleId = sample.SampleId;
        model.SampleName = sample.Name;
        model.DatasetName = sample.Dataset.Name;
        model.Light = sample.Light;
        model.KnownLivePct = sample.KnownLivePct;
        model.PreparedOn = sample.PreparedOn;

        var photos = await _db.Photos
            .Where(p => p.SampleId == sample.SampleId)
            .OrderByDescending(p => p.TakenAt)
            .Select(p => new { p.PhotoId, p.PhotoFile, p.Sharpness, p.TakenAt, p.LensId, CellCount = p.Cells.Count })
            .ToListAsync();
        model.Photos = photos
            .Select(p => new PhotoThumbViewModel(p.PhotoId, "/photos/" + p.PhotoFile, p.Sharpness, p.TakenAt, p.CellCount))
            .ToList();
        model.Sharpness = model.Photos.FirstOrDefault()?.Sharpness ?? 0;

        // start with the lens of the latest photo: the one that is most likely still in Miko
        var lens = model.Lenses.FirstOrDefault(l => l.LensId == photos.FirstOrDefault()?.LensId)
                   ?? model.Lenses.FirstOrDefault();
        model.LensId = lens?.LensId ?? 0;
        model.LensMagnification = lens?.Magnification ?? 0;

        return View(model);
    }

    // the "Take a photo" button: a form that posts sampleId, lensId and testPhoto.
    // testPhoto is true when the page found no microscope, then the picture comes from TestPhotos
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> TakePhoto(int sampleId, int lensId, bool testPhoto, CancellationToken ct)
    {
        var result = await _photos.TakeAsync(UserId, sampleId, lensId, testPhoto, ct);

        if (result.Status != TakePhotoStatus.Ok)
            TempData["Error"] = result.Message ?? "The photo could not be taken.";
        else if (!result.Photo!.Analysed)
            TempData["Info"] = (testPhoto ? "Test photo saved. " : "Photo saved. ") + "Miko could not look at it yet.";
        else if (testPhoto)
            TempData["Info"] = "Test photo saved, from the TestPhotos folder.";

        return RedirectToAction(nameof(Index), new { sampleId });   // stay on Scan
    }

    // the "Update Pi" button: sends this laptop's pi-camera/pi/stream.py to the Pi, which restarts with it
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdatePi(int sampleId, CancellationToken ct)
    {
        var (ok, message) = await _piUpdater.SendCodeAsync(ct);
        TempData[ok ? "Info" : "Error"] = message;
        return RedirectToAction(nameof(Index), new { sampleId });
    }
}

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
    private readonly PiSetup _piSetup;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;

    public ScanController(MikoContext db, PhotoService photos, PiSetup piSetup, IConfiguration config, IWebHostEnvironment env)
    {
        _db = db;
        _photos = photos;
        _piSetup = piSetup;
        _config = config;
        _env = env;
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

        model.Lenses = await _db.Lenses
            .OrderBy(l => l.Magnification)
            .Select(l => new LensOption(l.LensId, l.Name, l.Magnification))
            .ToListAsync();

        // nothing to scan yet: give a new user a first dataset and sample, so Scan always works
        if (!await _db.Samples.AnyAsync(s => s.Dataset.UserId == userId))
            await DbInitializer.CreateStarterSampleAsync(_db, userId);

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
        // FileExists: the database can know a photo whose file isn't on this laptop (repo cloned again)
        var photoFolder = Path.Combine(_env.ContentRootPath, "wwwroot", "photos");
        model.Photos = photos
            .Select(p => new PhotoThumbViewModel(p.PhotoId, ThumbUrl(photoFolder, p.PhotoFile), p.Sharpness, p.TakenAt, p.CellCount,
                System.IO.File.Exists(Path.Combine(photoFolder, p.PhotoFile))))   // System.IO: in a controller File() means "send a file"
            .ToList();
        model.Sharpness = model.Photos.FirstOrDefault()?.Sharpness ?? 0;

        // start with the lens of the latest photo: the one that is most likely still in Miko
        var lens = model.Lenses.FirstOrDefault(l => l.LensId == photos.FirstOrDefault()?.LensId)
                   ?? model.Lenses.FirstOrDefault();
        model.LensId = lens?.LensId ?? 0;
        model.LensMagnification = lens?.Magnification ?? 0;

        return View(model);
    }

    // the picture with the boxes when the ML service made one (PhotoService saves it under that name), else the plain photo
    private static string ThumbUrl(string photoFolder, string photoFile)
    {
        var markedName = "marked_" + Path.GetFileNameWithoutExtension(photoFile) + ".png";
        return System.IO.File.Exists(Path.Combine(photoFolder, "marked", markedName))
            ? "/photos/marked/" + markedName
            : "/photos/" + photoFile;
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

    // the "Set up Miko" button: copies the camera code to the Pi and turns it on (see Services/PiSetup.cs).
    // the password is only used for this one login, it isn't saved anywhere
    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult SetupMiko(int sampleId, string username, string password)
    {
        var (ok, message) = _piSetup.Run(username, password);
        TempData[ok ? "Info" : "Error"] = message;
        return RedirectToAction(nameof(Index), new { sampleId });
    }
}

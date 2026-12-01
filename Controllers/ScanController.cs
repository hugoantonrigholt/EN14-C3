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
    private readonly IConfiguration _config;

    public ScanController(MikoContext db, PhotoService photos, IConfiguration config)
    {
        _db = db;
        _photos = photos;
        _config = config;
    }

    // /Scan            -> the newest sample of the user
    // /Scan?sampleId=3 -> that sample
    [HttpGet]
    public async Task<IActionResult> Index(int? sampleId)
    {
        var userId = UserId;
        var model = new ScanViewModel();

        // the live view comes straight from the Pi to the browser. In test mode there is none
        if (_config["Camera:Mode"] == "Pi")
        {
            model.CameraUrl = (_config["Camera:PiBaseUrl"] ?? "").TrimEnd('/');
            model.StreamUrl = model.CameraUrl + (_config["Camera:StreamPath"] ?? "/stream");
        }

        // for now every photo is taken with the first lens
        var lens = await _db.Lenses.OrderBy(l => l.LensId).FirstOrDefaultAsync();
        model.LensId = lens?.LensId ?? 0;
        model.LensMagnification = lens?.Magnification ?? 0;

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
            .Select(p => new { p.PhotoId, p.PhotoFile, p.Sharpness, p.TakenAt, CellCount = p.Cells.Count })
            .ToListAsync();
        model.Photos = photos
            .Select(p => new PhotoThumbViewModel(p.PhotoId, "/photos/" + p.PhotoFile, p.Sharpness, p.TakenAt, p.CellCount))
            .ToList();
        model.Sharpness = model.Photos.FirstOrDefault()?.Sharpness ?? 0;

        return View(model);
    }

    // the "Take a photo" button: a form that posts sampleId and lensId
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> TakePhoto(int sampleId, int lensId, CancellationToken ct)
    {
        var result = await _photos.TakeAsync(UserId, sampleId, lensId, ct);

        if (result.Status != TakePhotoStatus.Ok)
            TempData["Error"] = result.Message ?? "The photo could not be taken.";
        else if (!result.Photo!.Analysed)
            TempData["Info"] = "Photo saved. Miko could not look at it yet.";

        return RedirectToAction(nameof(Index), new { sampleId });   // stay on Scan
    }
}
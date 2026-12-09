using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Mikos_Lab.Data;
using Mikos_Lab.ViewModels;

namespace Mikos_Lab.Controllers;

public class LabelController : AppController
{
    private readonly MikoContext _db;

    public LabelController(MikoContext db)
    {
        _db = db;
    }

    // /Label                       -> the newest photo of the user
    // /Label?sampleId=3            -> the newest photo of that sample (the sample picker)
    // /Label?photoId=5             -> that photo
    // /Label?photoId=5&cellId=12   -> that photo, with cell 12 selected
    // /Label?cellId=12             -> the photo that cell is on (used by Train's "Where it went wrong")
    [HttpGet]
    public async Task<IActionResult> Index(int? sampleId, int? photoId, int? cellId)
    {
        var userId = UserId;
        var model = new LabelViewModel();

        var labels = await _db.Labels.OrderBy(l => l.LabelId).ToListAsync();
        model.LabelOptions = labels.Select(l => new LabelOptionViewModel(l.LabelId, l.Name, l.Colour)).ToList();

        if (photoId == null && cellId != null)
        {
            photoId = await _db.Cells
                .Where(c => c.CellId == cellId && c.Photo.Sample.Dataset.UserId == userId)
                .Select(c => (int?)c.PhotoId)
                .FirstOrDefaultAsync();
        }

        // the sample picker: every sample of the user that has at least one photo, newest first
        model.Samples = await _db.Samples
            .Where(s => s.Dataset.UserId == userId && s.Photos.Any())
            .OrderByDescending(s => s.Photos.Max(p => p.TakenAt))
            .Select(s => new SampleOptionViewModel(s.SampleId, s.Name, s.Dataset.Name, s.Photos.Count))
            .ToListAsync();

        var photos = _db.Photos.Where(p => p.Sample.Dataset.UserId == userId);
        Models.Photo? photo;
        if (photoId != null)
            photo = await photos.FirstOrDefaultAsync(p => p.PhotoId == photoId);
        else if (sampleId != null)
            photo = await photos.Where(p => p.SampleId == sampleId).OrderByDescending(p => p.TakenAt).FirstOrDefaultAsync();
        else
            photo = await photos.OrderByDescending(p => p.TakenAt).FirstOrDefaultAsync();
        if (photo == null) return View(model);   // HasPhoto stays false

        model.HasPhoto = true;
        model.PhotoId = photo.PhotoId;
        model.PhotoUrl = "/photos/" + photo.PhotoFile;
        model.SampleId = photo.SampleId;

        // the photo picker: the photos of this sample, newest first
        model.Photos = await _db.Photos
            .Where(p => p.SampleId == photo.SampleId)
            .OrderByDescending(p => p.TakenAt)
            .Select(p => new PhotoOptionViewModel(p.PhotoId, p.TakenAt, p.Cells.Count))
            .ToListAsync();

        model.Cells = await _db.Cells
            .Where(c => c.PhotoId == photo.PhotoId)
            .OrderBy(c => c.CellId)
            .Select(c => new CellViewModel(
                c.CellId, c.X, c.Y, c.Radius,
                c.LabelId,
                c.Label == null ? null : c.Label.Name,
                c.Label == null ? null : c.Label.Colour,
                c.LabelledAt != null))
            .ToListAsync();

        model.SelectedCell = model.Cells.FirstOrDefault(c => c.CellId == cellId) ?? model.Cells.FirstOrDefault();

        // "Miko's labels": how many cells on this photo are Live, Dead, Unsure
        model.LabelCounts = labels
            .Select(l => new LabelCountViewModel(l.Name, model.Cells.Count(c => c.LabelId == l.LabelId)))
            .ToList();

        return View(model);
    }

    // "Save correction": the form posts the selected cell and the chosen label
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveCorrection(int cellId, int labelId)
    {
        var userId = UserId;

        var cell = await _db.Cells
            .FirstOrDefaultAsync(c => c.CellId == cellId && c.Photo.Sample.Dataset.UserId == userId);
        if (cell == null) return NotFound();

        if (!await _db.Labels.AnyAsync(l => l.LabelId == labelId)) return BadRequest("Unknown label.");

        cell.LabelId = labelId;
        cell.LabelledAt = DateTime.UtcNow;   // a student has now checked this cell
        await _db.SaveChangesAsync();

        return RedirectToAction(nameof(Index), new { photoId = cell.PhotoId, cellId = cell.CellId });
    }
}
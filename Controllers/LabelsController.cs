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
    // /Label?photoId=5             -> that photo
    // /Label?photoId=5&cellId=12   -> that photo, with cell 12 selected
    // /Label?cellId=12             -> the photo that cell is on (used by Train's "Where it went wrong")
    [HttpGet]
    public async Task<IActionResult> Index(int? photoId, int? cellId)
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

        var photos = _db.Photos.Where(p => p.Sample.Dataset.UserId == userId);
        var photo = photoId != null
            ? await photos.FirstOrDefaultAsync(p => p.PhotoId == photoId)
            : await photos.OrderByDescending(p => p.TakenAt).FirstOrDefaultAsync();
        if (photo == null) return View(model);   // HasPhoto stays false

        model.HasPhoto = true;
        model.PhotoId = photo.PhotoId;
        model.PhotoUrl = "/photos/" + photo.PhotoFile;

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
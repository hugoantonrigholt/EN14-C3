using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Mikos_Lab.Data;
using Mikos_Lab.Services;
using Mikos_Lab.ViewModels;

namespace Mikos_Lab.Controllers;

public class TrainController : AppController
{
    private readonly MikoContext _db;

    public TrainController(MikoContext db)
    {
        _db = db;
    }

    // /Train                 -> the newest dataset of the user
    // /Train?datasetId=2     -> that dataset
    [HttpGet]
    public async Task<IActionResult> Index(int? datasetId)
    {
        var userId = UserId;
        var model = new TrainViewModel();

        var datasets = _db.Datasets.Include(d => d.BaseModel).Where(d => d.UserId == userId);
        var dataset = datasetId != null
            ? await datasets.FirstOrDefaultAsync(d => d.DatasetId == datasetId)
            : await datasets.OrderByDescending(d => d.CreatedAt).FirstOrDefaultAsync();
        if (dataset == null) return View(model);   // HasDataset stays false

        model.HasDataset = true;
        model.DatasetId = dataset.DatasetId;
        model.DatasetName = dataset.Name;
        model.MinLabels = dataset.BaseModel.MinLabels;
        model.CellsLabelled = await CountLabelledAsync(dataset.DatasetId);

        var latest = await _db.ModelVersions
            .Where(v => v.DatasetId == dataset.DatasetId)
            .OrderByDescending(v => v.VersionNo)
            .Select(v => new { v.VersionNo, v.Accuracy })
            .FirstOrDefaultAsync();
        if (latest != null)
        {
            model.LatestVersionNo = latest.VersionNo;
            if (latest.Accuracy != null) model.AccuracyPercent = Stats.AccuracyPercent(latest.Accuracy.Value);
        }

        // TODO (ML integration): set model.IsTraining and model.ProgressPercent from the running training

        // "Where it went wrong": cells where Miko's prediction differs from what the student chose
        model.Mistakes = await _db.Predictions
            .Where(p => p.Cell.Photo.Sample.DatasetId == dataset.DatasetId
                        && p.Cell.LabelledAt != null
                        && p.Cell.LabelId != null
                        && p.LabelId != p.Cell.LabelId)
            .OrderByDescending(p => p.Confidence)
            .Take(6)
            .Select(p => new MistakeViewModel(
                p.CellId, p.Cell.PhotoId, p.Label.Name, p.Cell.Label.Name, p.Confidence))
            .ToListAsync();

        return View(model);
    }

    // "Start training"
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Start(int datasetId)
    {
        var dataset = await _db.Datasets
            .Include(d => d.BaseModel)
            .FirstOrDefaultAsync(d => d.DatasetId == datasetId && d.UserId == UserId);
        if (dataset == null) return NotFound();

        var labelled = await CountLabelledAsync(datasetId);
        if (labelled < dataset.BaseModel.MinLabels)
        {
            TempData["Error"] = $"Label at least {dataset.BaseModel.MinLabels} cells first (you have {labelled}).";
        }
        else
        {
            // TODO (ML integration): send the labelled cells to the ML service and start training
            TempData["Info"] = "Training is not connected yet.";
        }

        return RedirectToAction(nameof(Index), new { datasetId });
    }

    // The Train page asks this every few seconds while Miko is learning.
    // TODO (ML integration): return the real state and progress.
    [HttpGet]
    public IActionResult Status(int datasetId)
    {
        return Json(new { state = "idle", progress = 0 });
    }

    private Task<int> CountLabelledAsync(int datasetId) =>
        _db.Cells.CountAsync(c => c.Photo.Sample.DatasetId == datasetId
                                  && c.LabelledAt != null
                                  && c.LabelId != null
                                  && c.Label.UsedInTraining);
}
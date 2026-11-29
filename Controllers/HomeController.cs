using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Mikos_Lab.Data;
using Mikos_Lab.Services;
using Mikos_Lab.ViewModels;

namespace Mikos_Lab.Controllers;

public class HomeController : AppController
{
    private readonly MikoContext _db;

    public HomeController(MikoContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index()
    {
        var userId = UserId;
        var model = new HomeViewModel();

        // "Your datasets" cards, and from them the Datasets and Photos stat cards
        model.Datasets = await _db.Datasets
            .Where(d => d.UserId == userId)
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new DatasetCardViewModel(
                d.DatasetId,
                d.Name,
                d.CreatedAt,
                d.Samples.SelectMany(s => s.Photos).Count(),
                d.Samples.SelectMany(s => s.Photos).SelectMany(p => p.Cells).Count()))
            .ToListAsync();
        model.DatasetCount = model.Datasets.Count;
        model.PhotoCount = model.Datasets.Sum(d => d.PhotoCount);

        // "Cells labelled" = cells that a student has checked or labelled, per label
        var perLabel = await _db.Cells
            .Where(c => c.Photo.Sample.Dataset.UserId == userId && c.LabelledAt != null && c.LabelId != null)
            .GroupBy(c => c.LabelId)
            .Select(g => new { LabelId = g.Key, Count = g.Count() })
            .ToListAsync();
        var countByLabel = perLabel
            .Where(x => x.LabelId != null)
            .ToDictionary(x => x.LabelId!.Value, x => x.Count);
        model.CellsLabelled = countByLabel.Values.Sum();

        // "Labels per group": every label, also when its count is 0
        var labels = await _db.Labels.OrderBy(l => l.LabelId).ToListAsync();
        model.LabelGroups = labels
            .Select(l =>
            {
                var count = countByLabel.GetValueOrDefault(l.LabelId);
                return new LabelGroupViewModel(l.Name, count, Stats.Percent(count, model.CellsLabelled));
            })
            .ToList();

        // "Last result" = % infected in the most recent measurement
        var lastMeasurementId = await _db.Measurements
            .Where(m => m.Sample.Dataset.UserId == userId)
            .OrderByDescending(m => m.MeasuredAt)
            .Select(m => (int?)m.MeasurementId)
            .FirstOrDefaultAsync();
        if (lastMeasurementId != null)
        {
            var total = await _db.Predictions.CountAsync(p => p.MeasurementId == lastMeasurementId);
            var infected = await _db.Predictions.CountAsync(
                p => p.MeasurementId == lastMeasurementId && p.Label.Name == "Infected");
            if (total > 0) model.LastInfectedPercent = Stats.Percent(infected, total);
        }

        // "AI getting smarter": accuracy of the last 4 versions of the dataset trained most recently
        var latestDatasetId = await _db.ModelVersions
            .Where(v => v.Dataset.UserId == userId)
            .OrderByDescending(v => v.TrainedAt)
            .Select(v => (int?)v.DatasetId)
            .FirstOrDefaultAsync();
        if (latestDatasetId != null)
        {
            var versions = await _db.ModelVersions
                .Where(v => v.DatasetId == latestDatasetId && v.Accuracy != null)
                .OrderByDescending(v => v.VersionNo)
                .Take(4)
                .Select(v => new { v.VersionNo, v.Accuracy })
                .ToListAsync();
            model.Accuracy = versions
                .OrderBy(v => v.VersionNo)
                .Select(v => new AccuracyBarViewModel("V" + v.VersionNo, Stats.AccuracyPercent(v.Accuracy!.Value)))
                .ToList();
        }

        return View(model);
    }
}
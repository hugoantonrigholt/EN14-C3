using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Mikos_Lab.Data;
using Mikos_Lab.Models;
using Mikos_Lab.Services;
using Mikos_Lab.ViewModels;

namespace Mikos_Lab.Controllers;

public class MeasureController : AppController
{
    private readonly MikoContext _db;

    public MeasureController(MikoContext db)
    {
        _db = db;
    }

    // /Measure                -> the newest dataset
    // /Measure?datasetId=2    -> that dataset (Home's dataset cards link here)
    [HttpGet]
    public async Task<IActionResult> Index(int? datasetId)
    {
        var userId = UserId;
        var model = new MeasureViewModel();

        var datasets = await _db.Datasets
            .Where(d => d.UserId == userId)
            .OrderBy(d => d.CreatedAt)
            .ToListAsync();

        foreach (var d in datasets)
            model.Results.Add(await BuildResultAsync(d));

        model.SelectedDatasetId = datasetId ?? datasets.LastOrDefault()?.DatasetId ?? 0;
        model.Selected = model.Results.FirstOrDefault(r => r.DatasetId == model.SelectedDatasetId);

        return View(model);
    }

    // Result of a dataset = its most recent measurement
    private async Task<DatasetResultViewModel> BuildResultAsync(Dataset dataset)
    {
        var result = new DatasetResultViewModel { DatasetId = dataset.DatasetId, Name = dataset.Name };

        var last = await _db.Measurements
            .Where(m => m.Sample.DatasetId == dataset.DatasetId)
            .OrderByDescending(m => m.MeasuredAt)
            .Select(m => new { m.MeasurementId, m.MeasuredAt, m.Sample.KnownLivePct })
            .FirstOrDefaultAsync();
        if (last == null) return result;   // HasResult stays false

        var counts = await _db.Predictions
            .Where(p => p.MeasurementId == last.MeasurementId)
            .GroupBy(p => p.Label.Name)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .ToListAsync();

        int Get(string name) => counts.FirstOrDefault(c => c.Name == name)?.Count ?? 0;

        result.HasResult = true;
        result.MeasuredAt = last.MeasuredAt;
        result.KnownLivePercent = last.KnownLivePct;
        result.Uninfected = Get("Uninfected");
        result.Infected = Get("Infected");
        result.Total = counts.Sum(c => c.Count);
        result.UninfectedPercent = Stats.Percent(result.Uninfected, result.Total);
        result.InfectedPercent = Stats.Percent(result.Infected, result.Total);
        return result;
    }
}
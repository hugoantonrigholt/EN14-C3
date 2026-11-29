namespace Mikos_Lab.ViewModels;

// Everything the Home page shows, in one box.
public class HomeViewModel
{
    // the four stat cards
    public int DatasetCount { get; set; }
    public int PhotoCount { get; set; }
    public int CellsLabelled { get; set; }
    public int? LastInfectedPercent { get; set; }   // null = no measurement yet

    // "Your datasets"
    public List<DatasetCardViewModel> Datasets { get; set; } = new();

    // "Labels per group" (Uninfected, Infected, Unsure)
    public List<LabelGroupViewModel> LabelGroups { get; set; } = new();

    // "AI getting smarter" (accuracy per version)
    public List<AccuracyBarViewModel> Accuracy { get; set; } = new();
}

public record DatasetCardViewModel(int DatasetId, string Name, DateTime CreatedAt, int PhotoCount, int CellCount);

public record LabelGroupViewModel(string Name, int CellCount, int Percent);

public record AccuracyBarViewModel(string Version, int Percent);
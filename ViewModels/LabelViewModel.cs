namespace Mikos_Lab.ViewModels;

public class LabelViewModel
{
    public bool HasPhoto { get; set; }
    public int PhotoId { get; set; }
    public string PhotoUrl { get; set; } = "";
    public int SampleId { get; set; }

    public List<SampleOptionViewModel> Samples { get; set; } = new();   // the sample picker
    public List<PhotoOptionViewModel> Photos { get; set; } = new();     // the photos of the chosen sample

    public List<CellViewModel> Cells { get; set; } = new();     // the marked cells on the image
    public CellViewModel? SelectedCell { get; set; }            // "Selected cell"
    public List<LabelOptionViewModel> LabelOptions { get; set; } = new();  // Live / Dead / Unsure buttons
    public List<LabelCountViewModel> LabelCounts { get; set; } = new();    // "Miko's labels"
}

// Changed = a student has checked or corrected this cell (shows the "label changed" icon)
public record CellViewModel(
    int CellId, int X, int Y, int Radius,
    int? LabelId, string? LabelName, string? LabelColour, bool Changed);

public record LabelOptionViewModel(int LabelId, string Name, string Colour);

public record LabelCountViewModel(string Name, int Count);

public record SampleOptionViewModel(int SampleId, string Name, string DatasetName, int PhotoCount);

public record PhotoOptionViewModel(int PhotoId, DateTime TakenAt, int CellCount);
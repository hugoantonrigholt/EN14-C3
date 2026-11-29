namespace Mikos_Lab.ViewModels;

public class LabelViewModel
{
    public bool HasPhoto { get; set; }
    public int PhotoId { get; set; }
    public string PhotoUrl { get; set; } = "";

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
namespace Mikos_Lab.ViewModels;

public class TrainViewModel
{
    public bool HasDataset { get; set; }
    public int DatasetId { get; set; }
    public string DatasetName { get; set; } = "";

    public int CellsLabelled { get; set; }
    public int MinLabels { get; set; }                 // how many labels the base model needs
    public bool CanTrain => CellsLabelled >= MinLabels && !IsTraining;

    public int LatestVersionNo { get; set; }           // 0 = no trained version yet ("Model V4")
    public int? AccuracyPercent { get; set; }          // null = no accuracy yet

    // while Miko is training (filled in when the ML integration is done)
    public bool IsTraining { get; set; }
    public int ProgressPercent { get; set; }

    public List<MistakeViewModel> Mistakes { get; set; } = new();   // "Where it went wrong"
}

public record MistakeViewModel(int CellId, int PhotoId, string? PredictedLabel, string? CorrectLabel, double Confidence);
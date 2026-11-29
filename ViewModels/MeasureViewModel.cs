namespace Mikos_Lab.ViewModels;

public class MeasureViewModel
{
    public int SelectedDatasetId { get; set; }
    public DatasetResultViewModel? Selected { get; set; }                    // results shown on the page
    public List<DatasetResultViewModel> Results { get; set; } = new();       // all datasets, for the buttons and "Compare datasets"
}

public class DatasetResultViewModel
{
    public int DatasetId { get; set; }
    public string Name { get; set; } = "";
    public bool HasResult { get; set; }              // false = no measurement yet
    public DateTime? MeasuredAt { get; set; }

    public int Total { get; set; }
    public int Uninfected { get; set; }
    public int Infected { get; set; }
    public int UninfectedPercent { get; set; }
    public int InfectedPercent { get; set; }

    public double? KnownLivePercent { get; set; }    // from the database column KnownLivePct (the column keeps its old name)
}
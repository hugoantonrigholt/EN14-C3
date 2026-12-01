namespace Mikos_Lab.ViewModels;

public class ScanViewModel
{
    public bool HasSample { get; set; }          // false = the user has no sample yet
    public int SampleId { get; set; }
    public string SampleName { get; set; } = "";
    public string DatasetName { get; set; } = "";
    public string Light { get; set; } = "";
    public double? KnownLivePct { get; set; }
    public DateOnly PreparedOn { get; set; }

    public int LensId { get; set; }              // the lens the photos are taken with
    public int LensMagnification { get; set; }   // "Zoom 40x"

    public string StreamUrl { get; set; } = ""; // address of the live view from the Pi, empty in test mode
    public string CameraUrl { get; set; } = ""; // the Pi itself, for the live sharpness and the lock/calibrate buttons. empty in test mode
    public double Sharpness { get; set; }        // sharpness of the latest photo
    public List<PhotoThumbViewModel> Photos { get; set; } = new();  // "photos of this sample"
}

public record PhotoThumbViewModel(int PhotoId, string PhotoUrl, double Sharpness, DateTime TakenAt, int CellCount);
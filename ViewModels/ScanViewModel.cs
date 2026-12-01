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

    public List<LensOption> Lenses { get; set; } = new();  // the lens dropdown next to Take a photo
    public int LensId { get; set; }              // the lens selected at the start: the one of the latest photo
    public int LensMagnification { get; set; }   // "Zoom 40x"

    public string CameraUrl { get; set; } = "";     // the Pi, the browser asks it for /info, /sharpness, /lock ...
    public string StreamUrl { get; set; } = "";     // the live view from the Pi
    public string PiCodeVersion { get; set; } = ""; // fingerprint of this laptop's stream.py, to compare with the Pi's
    public double Sharpness { get; set; }        // sharpness of the latest photo
    public List<PhotoThumbViewModel> Photos { get; set; } = new();  // "photos of this sample"
}

public record LensOption(int LensId, string Name, int Magnification);

public record PhotoThumbViewModel(int PhotoId, string PhotoUrl, double Sharpness, DateTime TakenAt, int CellCount);

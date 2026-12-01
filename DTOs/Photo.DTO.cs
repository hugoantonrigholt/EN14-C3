namespace Mikos_Lab.DTOs;

// what the caller sends to POST /api/photos/take. TestPhoto = true takes one from the TestPhotos folder
public record TakePhotoRequest(int SampleId, int LensId, bool TestPhoto = false);

// what comes back. Analysed is false when the ML service could not be reached:
// the photo is still saved, it just has no cells yet.
public record PhotoDto(
    int PhotoId,
    int SampleId,
    string PhotoUrl,
    double Sharpness,
    DateTime TakenAt,
    bool Analysed,
    List<FoundCellDto> Cells,
    CountsDto? Counts,
    string? MarkedPhotoUrl = null);   // the picture with the boxes, null if there is none
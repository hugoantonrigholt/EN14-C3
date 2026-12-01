namespace Mikos_Lab.DTOs;

// The answer shape agreed with Ander for POST /find-cells.
// JSON names are lower case ("x", "label"); .NET matches them regardless of case.
public record FoundCellDto(int X, int Y, int Radius, string Label, double Confidence);

public record CountsDto(int Uninfected, int Infected);

// MarkedImage: the picture with the boxes as a base64 text (a PNG). Only filled when the back-end asks for it.
public record FindCellsResponse(List<FoundCellDto> Cells, CountsDto Counts, string? MarkedImage = null);
namespace Mikos_Lab.DTOs;

// The answer shape agreed with Ander for POST /find-cells.
// JSON names are lower case ("x", "label"); .NET matches them regardless of case.
public record FoundCellDto(int X, int Y, int Radius, string Label, double Confidence);

public record CountsDto(int Uninfected, int Infected);

public record FindCellsResponse(List<FoundCellDto> Cells, CountsDto Counts);
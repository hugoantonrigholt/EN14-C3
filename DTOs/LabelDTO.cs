namespace Mikos_Lab.DTOs;

// what GET /api/labels sends for each label
public record LabelDto(int LabelId, string Name, string Colour, bool UsedInTraining);
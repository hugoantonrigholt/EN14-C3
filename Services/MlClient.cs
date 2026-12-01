using System.Globalization;
using System.Net.Http.Json;
using Mikos_Lab.DTOs;

namespace Mikos_Lab.Services;

// The back-end's connection to Ander's ML service.
public interface IMlClient
{
    Task<FindCellsResponse> FindCellsAsync(
        string photoPath, double umPerPx, string? modelFile = null,
        bool markedImage = false, CancellationToken ct = default);
}

public class MlClient : IMlClient
{
    private readonly HttpClient _http; // its BaseAddress is MlService:BaseUrl (see Program.cs)

    public MlClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<FindCellsResponse> FindCellsAsync(
        string photoPath, double umPerPx, string? modelFile = null,
        bool markedImage = false, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(photoPath);

        // multipart/form-data: the same kind of request a file upload form sends
        using var form = new MultipartFormDataContent();
        form.Add(new StreamContent(stream), "photo", Path.GetFileName(photoPath));
        // InvariantCulture: always "0.5", never "0,5" (a Dutch computer would write a comma)
        form.Add(new StringContent(umPerPx.ToString(CultureInfo.InvariantCulture)), "umPerPx");
        if (modelFile != null)
            form.Add(new StringContent(modelFile), "modelFile");
        if (markedImage)
            form.Add(new StringContent("true"), "markedImage"); // also send back the picture with the boxes

        using var response = await _http.PostAsync("/find-cells", form, ct);
        response.EnsureSuccessStatusCode(); // throws HttpRequestException on 4xx / 5xx

        var result = await response.Content.ReadFromJsonAsync<FindCellsResponse>(ct);
        return result ?? throw new InvalidOperationException("The ML service sent an empty answer.");
    }
}
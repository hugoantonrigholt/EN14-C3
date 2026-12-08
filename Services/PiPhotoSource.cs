namespace Mikos_Lab.Services;

// Takes the photo from the Pi camera: asks the Pi for one still picture (GET <PiBaseUrl>/still.jpg).
// The live view is not handled here: the browser shows the stream itself (see Scan/Index.cshtml).
public class PiPhotoSource : IPhotoSource
{
    private readonly HttpClient _http;
    private readonly PiLocator _locator;   // miko.local, or the cable address the Scan page found Miko on

    public PiPhotoSource(HttpClient http, PiLocator locator)
    {
        _http = http;
        _locator = locator;
    }

    public async Task<(byte[] Bytes, string Extension, double Sharpness)> TakePhotoAsync(CancellationToken ct = default)
    {
        try
        {
            // the full size photo, see pi-camera/README.md
            using var response = await _http.GetAsync(new Uri(_locator.Current, "/still.jpg"), ct);
            response.EnsureSuccessStatusCode();

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            var type = response.Content.Headers.ContentType?.MediaType;
            var extension = type == "image/png" ? ".png" : ".jpg";

            // the Pi sends the sharpness of that moment along as a header, 0 to 1 (see pi-camera/README.md)
            double sharpness = 0;
            if (response.Headers.TryGetValues("X-Sharpness", out var values)
                && double.TryParse(values.First(), System.Globalization.CultureInfo.InvariantCulture, out var score))
                sharpness = Math.Round(score * 100, 1);   // we store 0 to 100, like the bar
            return (bytes, extension, sharpness);
        }
        // PhotoService answers "camera failed" for InvalidOperationException, so the errors are turned into that
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"Could not reach the Pi camera at {_locator.Current}: {ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"The Pi camera at {_locator.Current} did not answer in 15 seconds.", ex);
        }
    }
}
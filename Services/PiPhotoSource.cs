namespace Mikos_Lab.Services;

// Takes the photo from the Pi camera: asks the Pi for one still picture (GET <PiBaseUrl><CapturePath>).
// The live view is not handled here: the browser shows the stream itself (see Scan/Index.cshtml).
public class PiPhotoSource : IPhotoSource
{
    private readonly HttpClient _http;   // its BaseAddress is Camera:PiBaseUrl (see Program.cs)
    private readonly string _capturePath;

    public PiPhotoSource(HttpClient http, IConfiguration config)
    {
        _http = http;
        _capturePath = config["Camera:CapturePath"] ?? "/still.jpg";   // the full size photo, see pi-camera/README.md
    }

    public async Task<(byte[] Bytes, string Extension)> TakePhotoAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(_capturePath, ct);
            response.EnsureSuccessStatusCode();

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            var type = response.Content.Headers.ContentType?.MediaType;
            var extension = type == "image/png" ? ".png" : ".jpg";
            return (bytes, extension);
        }
        // PhotoService answers "camera failed" for InvalidOperationException, so the errors are turned into that
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("Could not reach the Pi camera: " + ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("The Pi camera did not answer in time.", ex);
        }
    }
}
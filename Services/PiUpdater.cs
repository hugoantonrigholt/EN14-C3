using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;

namespace Mikos_Lab.Services;

// Sends this laptop's copy of pi-camera/pi/stream.py to the Pi (the Update Pi button on Scan).
// The Pi checks it, swaps it in and restarts with it, so nobody has to ssh in for new camera code.
public class PiUpdater
{
    private readonly HttpClient _http;   // its BaseAddress is Camera:PiBaseUrl (see Program.cs)
    private readonly string _codeFile;

    public PiUpdater(HttpClient http, IWebHostEnvironment env)
    {
        _http = http;
        _codeFile = Path.Combine(env.ContentRootPath, "pi-camera", "pi", "stream.py");
    }

    // Short fingerprint of the code, made the same way as version_of() in stream.py,
    // so the Scan page can compare it with the "version" the Pi sends in /info.
    // \r\n -> \n first: Windows and the Pi save line ends differently, that isn't a change.
    public string LocalVersion()
    {
        if (!File.Exists(_codeFile)) return "";
        var code = File.ReadAllText(_codeFile).Replace("\r\n", "\n");
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(code));
        return Convert.ToHexString(hash).ToLowerInvariant()[..8];
    }

    // Ok = the Pi took the code and restarts. Message = what to show on the Scan page.
    public async Task<(bool Ok, string Message)> SendCodeAsync(CancellationToken ct = default)
    {
        var code = await File.ReadAllTextAsync(_codeFile, ct);
        try
        {
            using var response = await _http.PostAsync("/update", new StringContent(code, Encoding.UTF8, "text/plain"), ct);

            // code from before /update existed answers 404: that one time it has to be copied by hand
            if (response.StatusCode == HttpStatusCode.NotFound)
                return (false, "Miko runs camera code from before Update Pi existed. Copy stream.py over once by hand, see pi-camera/SETUP.md.");

            var answer = await response.Content.ReadFromJsonAsync<PiAnswer>(ct);
            if (response.IsSuccessStatusCode)
                return (true, answer?.Message ?? "Miko restarts with the new code.");
            return (false, "Miko refused the new code: " + (answer?.Error ?? response.StatusCode.ToString()));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return (false, "Could not reach Miko: " + ex.Message);
        }
    }

    // what /update answers, e.g. { "ok": true, "message": "..." } or { "ok": false, "error": "line 12: ..." }
    private record PiAnswer(string? Message, string? Error);
}

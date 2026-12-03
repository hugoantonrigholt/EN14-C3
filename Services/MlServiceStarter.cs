using System.Diagnostics;

namespace Mikos_Lab.Services;

// Starts Ander's ML service (machine_learning/main.py) together with the app,
// so `dotnet watch` is the only thing anyone has to run.
// No Python set up on this laptop? Then it only logs how to set it up, and the app
// works as before: photos are saved, they just get no cells.
public class MlServiceStarter : IHostedService
{
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<MlServiceStarter> _logger;
    private Process? _process; // only set when we started it ourselves

    public MlServiceStarter(IConfiguration config, IWebHostEnvironment env, ILogger<MlServiceStarter> logger)
    {
        _config = config;
        _env = env;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken ct)
    {
        var address = new Uri(_config["MlService:BaseUrl"]!);

        // already running? (Ander started it by hand, or one is left from the last run) then use that one
        if (await IsRunningAsync(address))
        {
            _logger.LogInformation("ML service already running on {Address}", address);
            return;
        }

        var folder = Path.Combine(_env.ContentRootPath, "machine_learning");
        // the venv keeps python in Scripts on Windows and in bin on Mac
        var python = OperatingSystem.IsWindows()
            ? Path.Combine(folder, ".venv", "Scripts", "python.exe")
            : Path.Combine(folder, ".venv", "bin", "python");

        if (!File.Exists(python))
        {
            _logger.LogWarning("ML service not set up on this laptop, photos get no cells. " +
                               "To set it up once, see GETTING-STARTED.md, \"The ML part\"");
            return;
        }

        // no output redirect: the service writes into this same terminal
        var start = new ProcessStartInfo
        {
            FileName = python,
            Arguments = $"-m uvicorn main:app --host {address.Host} --port {address.Port}",
            WorkingDirectory = folder,
            UseShellExecute = false
        };
        // python holds back print() lines when it isn't writing to a terminal itself; this shows them right away
        start.Environment["PYTHONUNBUFFERED"] = "1";
        _process = Process.Start(start);
        _logger.LogInformation("Starting the ML service on {Address}, the model takes a few seconds to load", address);
    }

    public Task StopAsync(CancellationToken ct)
    {
        // stop the one we started, so no python keeps running after Ctrl+C
        if (_process is { HasExited: false })
            _process.Kill(entireProcessTree: true);
        return Task.CompletedTask;
    }

    private static async Task<bool> IsRunningAsync(Uri address)
    {
        // /docs is a page FastAPI always has
        using var http = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(1) };
        try
        {
            using var response = await http.GetAsync("/docs");
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false; // nothing answers on that port
        }
    }
}

using System.Diagnostics;

namespace Mikos_Lab.Services;

// Starts Ander's ML service (machine_learning/main.py) together with the app,
// so `dotnet watch` is the only thing anyone has to run, also on a new laptop:
// the first time, it makes machine_learning/.venv and installs requirements.txt by itself
// (about 1 GB, a few minutes). The app works meanwhile, photos just get no cells until the service is up.
// The only thing a laptop needs beforehand is Python 3 (see GETTING-STARTED.md).
public class MlServiceStarter : IHostedService
{
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<MlServiceStarter> _logger;
    private readonly CancellationTokenSource _stopping = new();
    private Process? _process;   // the ML service or the install step running now, only when we started it
    private Task? _work;

    public MlServiceStarter(IConfiguration config, IWebHostEnvironment env, ILogger<MlServiceStarter> logger)
    {
        _config = config;
        _env = env;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken ct)
    {
        // in the background: the install takes minutes, the web app must not wait for it
        _work = Task.Run(() => SetUpAndStartAsync(_stopping.Token));
        return Task.CompletedTask;
    }

    private async Task SetUpAndStartAsync(CancellationToken ct)
    {
        try
        {
            var address = new Uri(_config["MlService:BaseUrl"]!);

            // already running? (Ander started it by hand, or one is left from the last run) then use that one
            if (await IsRunningAsync(address))
            {
                _logger.LogInformation("ML service already running on {Address}", address);
                return;
            }

            var folder = Path.Combine(_env.ContentRootPath, "machine_learning");
            var venv = Path.Combine(folder, ".venv");
            // the venv keeps python in Scripts on Windows and in bin on Mac
            var python = OperatingSystem.IsWindows()
                ? Path.Combine(venv, "Scripts", "python.exe")
                : Path.Combine(venv, "bin", "python");
            var requirements = Path.Combine(folder, "requirements.txt");
            // written after a pip install that worked. missing (first time, or the install was stopped halfway)
            // or older than requirements.txt (someone added a package): install again
            var installed = Path.Combine(venv, "installed.txt");

            if (!File.Exists(installed) || File.GetLastWriteTimeUtc(requirements) > File.GetLastWriteTimeUtc(installed))
            {
                if (!await InstallAsync(folder, venv, python, requirements, ct)) return;
                await File.WriteAllTextAsync(installed, "pip install -r requirements.txt worked at " + DateTime.Now, ct);
            }

            ct.ThrowIfCancellationRequested();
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
        catch (OperationCanceledException)
        {
            // the app stops (Ctrl+C, or dotnet watch restarts it): the next start carries on
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not start the ML service, photos get no cells");
        }
    }

    // makes the venv when it isn't there, then installs requirements.txt in it
    private async Task<bool> InstallAsync(string folder, string venv, string python, string requirements, CancellationToken ct)
    {
        if (!File.Exists(python))
        {
            var system = await FindSystemPythonAsync(ct);
            if (system == null)
            {
                _logger.LogWarning("No Python 3 found on this laptop, so the ML service can't be set up and photos get no cells. " +
                                   "Install Python 3.12 (python.org, tick \"Add python.exe to PATH\") and start the app again");
                return false;
            }

            _logger.LogInformation("ML service: first start on this laptop, making machine_learning/.venv with {Python}", system.Value.Display);
            if (await RunAsync(system.Value.File, (system.Value.Args + $" -m venv \"{venv}\"").Trim(), folder, ct) != 0)
            {
                _logger.LogWarning("ML service: making the venv failed (see the lines above), photos get no cells");
                return false;
            }
        }

        _logger.LogInformation("ML service: installing requirements.txt, about 1 GB the first time. " +
                               "This takes a few minutes; the app works meanwhile, photos get no cells until it is done");
        var code = await RunAsync(python, $"-m pip install --disable-pip-version-check -r \"{requirements}\"", folder, ct);
        if (code != 0)
        {
            _logger.LogWarning("ML service: pip install failed (see the lines above), photos get no cells. It tries again at the next start");
            return false;
        }
        _logger.LogInformation("ML service: installed");
        return true;
    }

    // the first python 3.9 or newer that really runs. on Windows "py" is the launcher from python.org;
    // a plain "python" there can be the Microsoft Store stub, which only opens the Store, so the check must really run python
    private async Task<(string File, string Args, string Display)?> FindSystemPythonAsync(CancellationToken ct)
    {
        var candidates = OperatingSystem.IsWindows()
            ? new[] { ("py", "-3.12"), ("py", "-3"), ("python", ""), ("python3", "") }
            : new[] { ("python3.12", ""), ("python3", ""), ("python", "") };

        foreach (var (file, args) in candidates)
        {
            try
            {
                var check = new ProcessStartInfo(file, (args + " -c \"import sys; sys.exit(0 if sys.version_info >= (3, 9) else 1)\"").Trim())
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var p = Process.Start(check)!;
                await p.WaitForExitAsync(ct);
                if (p.ExitCode == 0) return (file, args, (file + " " + args).Trim());
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // not installed under this name, try the next one
            }
        }
        return null;
    }

    // runs one setup step with its output in this terminal, gives back the exit code
    private async Task<int> RunAsync(string file, string args, string folder, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(file, args) { WorkingDirectory = folder, UseShellExecute = false };
        start.Environment["PYTHONUNBUFFERED"] = "1";
        _process = Process.Start(start)!;
        await _process.WaitForExitAsync(ct);
        return _process.ExitCode;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _stopping.Cancel();
        // stop the one we started, so no python keeps running after Ctrl+C
        try
        {
            if (_process is { HasExited: false })
                _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // it just stopped by itself
        }
        if (_work != null) await _work;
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

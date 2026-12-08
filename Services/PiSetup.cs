using System.Net.Sockets;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace Mikos_Lab.Services;

// The "Set up Miko" button on Scan. Logs into the Pi over the network (ssh, with the username and
// password typed on the page), copies the camera code from pi-camera/pi and runs setup.sh there.
// That way nobody needs a terminal to set up a Pi or to give it new camera code.
public class PiSetup
{
    private static readonly string[] Files = { "stream.py", "openflexure_imx219.json", "miko-camera.service", "setup.sh" };

    private readonly PiLocator _locator;   // the addresses Miko can have: miko.local and its two cable addresses
    private readonly string _folder;       // pi-camera/pi in this project

    public PiSetup(PiLocator locator, IWebHostEnvironment env)
    {
        _locator = locator;
        _folder = Path.Combine(env.ContentRootPath, "pi-camera", "pi");
    }

    // Ok = Miko is set up. Message = what to show on the Scan page.
    public (bool Ok, string Message) Run(string username, string password)
    {
        // a new Pi has no camera server yet, so look for its ssh port (22) on every address it can have
        var (host, tried) = FindSsh();
        if (host == null)
            return (false, "Couldn't reach Miko: is it on, and on the same hotspot or cable as this laptop? Tried " + string.Join("; ", tried));

        try
        {
            // 1. copy the files to /tmp/miko on the Pi
            using (var sftp = new SftpClient(host, username, password))
            {
                sftp.ConnectionInfo.Timeout = TimeSpan.FromSeconds(10);
                sftp.OperationTimeout = TimeSpan.FromSeconds(30);  // without this a dropped hotspot hangs the page forever
                sftp.Connect();
                if (!sftp.Exists("/tmp/miko")) sftp.CreateDirectory("/tmp/miko");
                foreach (var file in Files)
                {
                    // \r\n -> \n: a checkout on Windows can have Windows line ends, the Pi's bash and systemd choke on those
                    var text = File.ReadAllText(Path.Combine(_folder, file)).Replace("\r\n", "\n");
                    using var upload = new MemoryStream(Encoding.UTF8.GetBytes(text));
                    sftp.UploadFile(upload, "/tmp/miko/" + file);
                }
            }

            // 2. run setup.sh as root. sudo -S reads the password from echo; the Pi's first user usually
            //    doesn't need it, but this works either way. ' in the password is escaped for bash
            using var ssh = new SshClient(host, username, password);
            ssh.ConnectionInfo.Timeout = TimeSpan.FromSeconds(10);
            ssh.Connect();
            var quoted = "'" + password.Replace("'", "'\\''") + "'";
            var command = ssh.CreateCommand($"echo {quoted} | sudo -S -p '' bash /tmp/miko/setup.sh");
            // 5 minutes: a Lite image installs picamera2 first. without a limit a dropped hotspot hangs the page forever
            command.CommandTimeout = TimeSpan.FromMinutes(5);
            command.Execute();

            var output = (command.Result + command.Error).Trim();
            if (command.ExitStatus != 0)
                return (false, $"Set up stopped on the Pi ({host}): " + output);

            // setup.sh starts every cable problem with WARNING and goes on: the camera works over the hotspot anyway.
            // shown as an error, so it doesn't drown in a green "set up" message
            var lines = output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var warnings = lines.Where(l => l.StartsWith("WARNING")).Select(l => l["WARNING".Length..].Trim()).ToList();
            if (warnings.Count > 0)
                return (false, $"Miko's camera is set up (via {host}), but the cable isn't: " + string.Join(" ", warnings) +
                               " The hotspot still works.");
            return (true, $"Miko is set up (via {host}): " + string.Join(", ", lines) + ". The live picture shows up in a few seconds.");
        }
        catch (SshAuthenticationException)
        {
            return (false, "Wrong username or password for Miko. Use the ones from Raspberry Pi Imager " +
                           "(and SSH with password login turned on there).");
        }
        catch (Exception ex) when (ex is SocketException or SshConnectionException or SshOperationTimeoutException)
        {
            return (false, $"Lost Miko at {host} during set up: did the hotspot or cable drop? ({ex.Message})");
        }
        catch (Exception ex) when (ex is SshException or IOException or ArgumentException)
        {
            // anything else ssh or file related: a message on the page, never an error page
            return (false, "Set up failed: " + ex.Message);
        }
    }

    // the first address where port 22 opens, and what happened at each one that didn't
    private (string? Host, List<string> Tried) FindSsh()
    {
        var tried = new List<string>();
        foreach (var host in _locator.Candidates.Select(c => c.Host).Distinct())
        {
            try
            {
                using var tcp = new TcpClient();
                if (tcp.ConnectAsync(host, 22).Wait(TimeSpan.FromSeconds(5)))
                    return (host, tried);
                tried.Add($"{host}: no answer in 5 s");
            }
            catch (AggregateException ex) when (ex.InnerException is SocketException se)
            {
                tried.Add(se.SocketErrorCode switch
                {
                    SocketError.HostNotFound or SocketError.NoData => $"{host}: name not found",
                    SocketError.ConnectionRefused => $"{host}: on the network but SSH is off (flash again with SSH on in Raspberry Pi Imager)",
                    _ => $"{host}: {se.SocketErrorCode}",
                });
            }
        }
        return (null, tried);
    }
}

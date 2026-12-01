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

    private readonly string _host;     // miko.local, taken from Camera:PiBaseUrl
    private readonly string _folder;   // pi-camera/pi in this project

    public PiSetup(IConfiguration config, IWebHostEnvironment env)
    {
        _host = new Uri(config["Camera:PiBaseUrl"]!).Host;
        _folder = Path.Combine(env.ContentRootPath, "pi-camera", "pi");
    }

    // Ok = Miko is set up. Message = what to show on the Scan page.
    public (bool Ok, string Message) Run(string username, string password)
    {
        try
        {
            // 1. copy the files to /tmp/miko on the Pi
            using (var sftp = new SftpClient(_host, username, password))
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
            using var ssh = new SshClient(_host, username, password);
            ssh.ConnectionInfo.Timeout = TimeSpan.FromSeconds(10);
            ssh.Connect();
            var quoted = "'" + password.Replace("'", "'\\''") + "'";
            var command = ssh.CreateCommand($"echo {quoted} | sudo -S -p '' bash /tmp/miko/setup.sh");
            // 5 minutes: a Lite image installs picamera2 first. without a limit a dropped hotspot hangs the page forever
            command.CommandTimeout = TimeSpan.FromMinutes(5);
            command.Execute();

            var output = (command.Result + command.Error).Trim();
            return command.ExitStatus == 0
                ? (true, "Miko is set up: " + output.Replace("\n", ", ") + ". The live picture shows up in a few seconds.")
                : (false, "Set up stopped on the Pi: " + output);
        }
        catch (SshAuthenticationException)
        {
            return (false, "Wrong username or password for Miko. Use the ones from Raspberry Pi Imager " +
                           "(and SSH with password login turned on there).");
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            // the Pi answered but nothing listens for ssh
            return (false, "Miko is on the network but SSH is off. Flash the card again with SSH on (password login) in Raspberry Pi Imager.");
        }
        catch (Exception ex) when (ex is SocketException or SshConnectionException or SshOperationTimeoutException)
        {
            return (false, $"Couldn't reach Miko at {_host}: is it on, and on the same hotspot or cable as this laptop? ({ex.Message})");
        }
        catch (Exception ex) when (ex is SshException or IOException or ArgumentException)
        {
            // anything else ssh or file related: a message on the page, never an error page
            return (false, "Set up failed: " + ex.Message);
        }
    }
}

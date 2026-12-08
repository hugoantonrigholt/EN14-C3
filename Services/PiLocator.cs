using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace Mikos_Lab.Services;

// Finds Miko, and when it can't, says why in plain words: the connection log on the Scan page.
// Miko can have three addresses:
//   miko.local    (Camera:PiBaseUrl) the name, works on the hotspot and usually on the cable
//   10.42.0.1     the Pi's own address on the cable, it hands out 10.42.0.x to the laptop
//   169.254.42.1  its backup address on the cable, for a laptop that gave itself 169.254.x.x
// (both cable addresses are set by pi-camera/pi/setup.sh). The first one that answers is used for
// photos and for Set up Miko, and the Scan page switches to it too.
public class PiLocator
{
    public const string CableAddress = "10.42.0.1";
    public const string BackupAddress = "169.254.42.1";

    private readonly Uri _configured;
    private readonly IHttpClientFactory _httpFactory;
    private Uri _current;

    public PiLocator(IConfiguration config, IHttpClientFactory httpFactory)
    {
        _configured = new Uri(config["Camera:PiBaseUrl"]!);
        _current = _configured;
        _httpFactory = httpFactory;
    }

    // the address that answered last, or miko.local before anything answered
    public Uri Current => _current;

    // the name first, then the cable addresses. the one that worked last goes first
    public IReadOnlyList<Uri> Candidates
    {
        get
        {
            var all = new List<Uri> { _current, _configured, WithHost(CableAddress), WithHost(BackupAddress) };
            return all.DistinctBy(u => u.ToString()).ToList();
        }
    }

    private Uri WithHost(string host) => new UriBuilder(_configured) { Host = host }.Uri;

    // tries every address at the same time (so it takes at most about 8 seconds) and writes down what happened
    public async Task<PiReport> FindAsync(CancellationToken ct = default)
    {
        var lines = new List<string>();
        var laptop = DescribeLaptop(lines);

        var probes = await Task.WhenAll(Candidates.Select(c => ProbeAsync(c, ct)));
        foreach (var probe in probes) lines.AddRange(probe.Lines);

        var found = probes.FirstOrDefault(p => p.Answered);
        string summary;
        if (found != null)
        {
            _current = found.Address;
            summary = $"Found Miko at {Show(found.Address)}, using that address from now on.";
            // how the pi sees its cable, only when it answers. tells more than the laptop can
            lines.AddRange(await DescribePiCableAsync(found.Address, ct));
        }
        else
        {
            summary = Conclusion(laptop, probes);
            lines.Add("=> " + summary);
        }

        return new PiReport(found == null ? null : Show(found.Address), summary, lines);
    }

    private static string Show(Uri address) => address.ToString().TrimEnd('/');

    // ---------- the laptop's own network ----------

    private record LaptopNetwork(bool HasCableAddress, bool HasSelfAssigned, bool HasWiredUp);

    // the laptop's adapters, and what they say about the cable
    private static LaptopNetwork DescribeLaptop(List<string> lines)
    {
        bool cableAddress = false, selfAssigned = false, wiredUp = false;

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            // windows lists its filter drivers ("WiFi-QoS Packet Scheduler-0000") and wi-fi direct ("Local Area
            // Connection* 6") as adapters too. they never have an address, so they'd only clutter the log
            if (nic.Name.Contains("Filter") || nic.Name.Contains("Scheduler") || nic.Name.StartsWith("Local Area Connection*")) continue;

            var addresses = nic.GetIPProperties().UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString())
                .ToList();
            if (addresses.Count == 0) continue;  // up but nothing on it: a plugged-in cable always gets at least 169.254.x.x
            var wired = IsRealWired(nic);
            var kind = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : wired ? "cable" : "other";
            lines.Add($"Laptop {kind} adapter '{nic.Name}' ({nic.Description}): {string.Join(", ", addresses)}");

            if (addresses.Any(a => a.StartsWith("10.42.0."))) cableAddress = true;
            if (!wired) continue;
            wiredUp = true;
            if (addresses.Any(a => a.StartsWith("169.254."))) selfAssigned = true;
        }

        if (cableAddress)
            lines.Add("Cable: this laptop has a 10.42.0.x address, so Miko handed it one over the cable.");
        else if (selfAssigned)
            lines.Add("Cable: plugged in, but Miko didn't hand out an address, so Windows gave itself a 169.254.x.x one. " +
                      $"Miko should still answer on its backup address {BackupAddress} (only after Set up Miko with the newest script).");
        else if (!wiredUp)
            lines.Add("Cable: no Ethernet adapter on this laptop is connected (no cable in, a cable without signal, or no Ethernet port).");
        else
            lines.Add("Cable: a cable is in, but its address isn't from Miko (10.42.0.x) or self-given (169.254.x.x): is it in a wall socket or a router instead of Miko?");

        return new LaptopNetwork(cableAddress, selfAssigned, wiredUp);
    }

    // Hyper-V, WSL, VirtualBox, VPN and Bluetooth adapters also call themselves Ethernet
    private static bool IsRealWired(NetworkInterface nic)
    {
        if (nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit))
            return false;
        var text = (nic.Name + " " + nic.Description).ToLowerInvariant();
        string[] virtualWords = ["virtual", "hyper-v", "vethernet", "vmware", "virtualbox", "bluetooth", "tap-", "wsl", "vpn",
                                 "wireguard", "tailscale", "loopback", "wi-fi direct", "miniport"];
        return !virtualWords.Any(text.Contains);
    }

    // ---------- one address ----------

    // Address: when it answered, with the IP address in it instead of miko.local
    private record Probe(Uri Address, bool Answered, List<string> Lines);

    // name -> address -> port open -> /info answers. stops at the first step that fails, and says which
    private async Task<Probe> ProbeAsync(Uri address, CancellationToken ct)
    {
        var lines = new List<string>();
        var name = $"{address.Host}:{address.Port}";
        var clock = Stopwatch.StartNew();

        // 1. the name. 10.42.0.1 is already an address, miko.local has to be looked up (mDNS)
        IPAddress ip;
        if (IPAddress.TryParse(address.Host, out var parsed))
        {
            ip = parsed;
        }
        else
        {
            try
            {
                // 6 s: windows' .local lookups are slow and flaky (seen: 45 ms, then 3 s, then nothing at all)
                using var nameTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                nameTimeout.CancelAfter(TimeSpan.FromSeconds(6));
                var found = await Dns.GetHostAddressesAsync(address.Host, AddressFamily.InterNetwork, nameTimeout.Token);
                if (found.Length == 0) throw new SocketException((int)SocketError.HostNotFound);
                ip = found[0];
                lines.Add($"{name}: the name points to {string.Join(", ", found.Select(f => f.ToString()))} ({clock.ElapsedMilliseconds} ms)" +
                          (found[0].ToString().StartsWith("10.42.0.") || found[0].ToString().StartsWith("169.254.") ? ", that's the cable" : ", that's the hotspot/Wi-Fi side"));
            }
            catch (SocketException)
            {
                lines.Add($"{name}: name not found. Nothing answered to '{address.Host}' on any network this laptop is on " +
                          "(Miko off or still starting, on another network, or Windows doesn't ask .local names on this adapter)");
                return new Probe(address, false, lines);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                lines.Add($"{name}: looking up the name took over 6 seconds, nothing answered");
                return new Probe(address, false, lines);
            }
        }

        // 2. is something listening on port 8000
        clock.Restart();
        try
        {
            using var tcp = new TcpClient();
            using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectTimeout.CancelAfter(TimeSpan.FromSeconds(3));
            await tcp.ConnectAsync(ip, address.Port, connectTimeout.Token);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            lines.Add($"{name}: {ip} is there, but refused port {address.Port}: the Pi is on, the camera server isn't running. Press Set up Miko");
            return new Probe(address, false, lines);
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.NetworkUnreachable or SocketError.HostUnreachable)
        {
            lines.Add($"{name}: no way to {ip} from this laptop ({ex.SocketErrorCode})");
            return new Probe(address, false, lines);
        }
        catch (SocketException ex)
        {
            lines.Add($"{name}: couldn't connect to {ip}: {ex.SocketErrorCode}");
            return new Probe(address, false, lines);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            lines.Add($"{name}: no answer from {ip} in 3 seconds: nothing with that address on any network this laptop is on");
            return new Probe(address, false, lines);
        }
        lines.Add($"{name}: port {address.Port} open ({clock.ElapsedMilliseconds} ms)");

        // 3. does the camera server answer. asked at the address itself, not the name: a second lookup of
        //    miko.local can take seconds again. and that address is what gets used from now on (photos, the
        //    page), so a slow name only costs time once. when the pi moves, the page looks again by itself
        var direct = new UriBuilder(address) { Host = ip.ToString() }.Uri;
        try
        {
            var http = _httpFactory.CreateClient("pi-probe");
            var info = await http.GetFromJsonAsync<JsonElement>(new Uri(direct, "/info"), ct);
            var cameraOk = info.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True;
            var error = info.TryGetProperty("camera_error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            lines.Add($"{name}: camera server answers, camera {(cameraOk ? "works" : "not working: " + (error ?? "starting"))}");
            return new Probe(direct, true, lines);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            lines.Add($"{name}: port open, but /info didn't answer properly: {ex.Message}");
            return new Probe(address, false, lines);
        }
    }

    // ---------- the cable from the pi's side ----------

    private async Task<List<string>> DescribePiCableAsync(Uri address, CancellationToken ct)
    {
        try
        {
            var http = _httpFactory.CreateClient("pi-probe");
            using var response = await http.GetAsync(new Uri(address, "/network"), ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return ["Miko's cable: the camera code on Miko is older and can't tell. Press Set up Miko to update it"];
            response.EnsureSuccessStatusCode();
            var n = await response.Content.ReadFromJsonAsync<JsonElement>(ct);

            bool Flag(string key) => n.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
            string List(string key) => n.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array
                ? string.Join("; ", v.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)))
                : "";

            var eth = List("eth0_addresses");
            var leases = List("leases");
            return
            [
                $"Miko's cable: {(Flag("cable_plugged_in") ? "a cable is in" : "no cable in (or nothing on the other end)")}, " +
                $"profile miko-cable {(Flag("miko_cable_profile") ? (Flag("miko_cable_active") ? "on" : "made but OFF") : "MISSING (press Set up Miko)")}, " +
                $"{(Flag("hands_out_addresses") ? "hands out addresses" : "does NOT hand out addresses")}",
                $"Miko's cable addresses: {(eth == "" ? "none" : eth)}",
                $"Laptops that got an address from Miko: {(leases == "" ? "none" : leases)}",
            ];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return [$"Miko's cable: couldn't ask ({ex.Message})"];
        }
    }

    // one sentence: the most likely reason, from what the laptop and the probes saw
    private static string Conclusion(LaptopNetwork laptop, Probe[] probes)
    {
        var refused = probes.Any(p => p.Lines.Any(l => l.Contains("refused port")));
        if (refused)
            return "Miko is on the network but its camera server isn't running: press Set up Miko.";
        if (laptop.HasCableAddress)
            return "The cable gave this laptop an address, but the camera server doesn't answer: Miko may still be starting, wait a minute.";
        if (laptop.HasSelfAssigned)
            return "The cable is in, but Miko didn't give this laptop an address. Unplug the cable from the laptop and plug it back in " +
                   "once Miko has been on for a minute. Still nothing: put Miko on the hotspot and press Set up Miko, then read its message.";
        if (laptop.HasWiredUp)
            return "The cable doesn't seem to go to Miko. Use the hotspot, or plug the cable straight into Miko.";
        return "Miko isn't on any network this laptop is on. Put this laptop on Miko's hotspot, or plug in the cable to Miko.";
    }
}

// what the Scan page gets from /Scan/FindMiko
public record PiReport(string? Found, string Summary, List<string> Lines);

namespace Mikos_Lab.Services;

// Where a photo comes from. Today: a test folder. Later: the Pi camera.
// The controller only knows this interface, so switching to the Pi means writing
// one new class and changing one line in Program.cs.
public interface IPhotoSource
{
    // Sharpness: 0 to 100, how sharp the picture was when it was taken. 0 = not known
    Task<(byte[] Bytes, string Extension, double Sharpness)> TakePhotoAsync(CancellationToken ct = default);
}

public class TestFolderPhotoSource : IPhotoSource
{
    private static readonly string[] Allowed = { ".jpg", ".jpeg", ".png" };
    private readonly string _folder;

    public TestFolderPhotoSource(IConfiguration config, IWebHostEnvironment env)
    {
        var configured = config["Camera:TestFolder"] ?? "TestPhotos";
        // a relative path is relative to the project folder
        _folder = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(env.ContentRootPath, configured);
    }

    public async Task<(byte[] Bytes, string Extension, double Sharpness)> TakePhotoAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(_folder))
            throw new InvalidOperationException($"Test folder not found: {_folder}");

        var files = Directory.GetFiles(_folder)
            .Where(f => Allowed.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .ToArray();
        if (files.Length == 0)
            throw new InvalidOperationException($"No photos in test folder: {_folder}");

        var pick = files[Random.Shared.Next(files.Length)];
        var bytes = await File.ReadAllBytesAsync(pick, ct);
        return (bytes, Path.GetExtension(pick).ToLowerInvariant(), 0);   // a test photo has no sharpness
    }
}
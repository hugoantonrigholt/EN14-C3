namespace Mikos_Lab.Services;

// Where a photo comes from: the Pi camera (PiPhotoSource) or the TestPhotos folder (below).
// PhotoService picks one per photo, so the same code works with and without a microscope.
public interface IPhotoSource
{
    // Sharpness: 0 to 100, how sharp the picture was when it was taken. 0 = not known
    Task<(byte[] Bytes, string Extension, double Sharpness)> TakePhotoAsync(CancellationToken ct = default);
}

public class TestFolderPhotoSource : IPhotoSource
{
    private static readonly string[] Allowed = { ".jpg", ".jpeg", ".png" };
    private readonly string _folder;

    public TestFolderPhotoSource(IWebHostEnvironment env)
    {
        _folder = Path.Combine(env.ContentRootPath, "TestPhotos");   // the folder in the project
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
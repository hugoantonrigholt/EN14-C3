using Microsoft.EntityFrameworkCore;
using Mikos_Lab.Models;

namespace Mikos_Lab.Data;

// Runs when the app starts (see Program.cs), so every laptop works after `dotnet watch`
// without running `dotnet ef database update` or adding rows by hand.
public static class DbInitializer
{
    public static void Run(MikoContext db, IWebHostEnvironment env, ILogger logger)
    {
        var photoFolder = Path.Combine(env.ContentRootPath, "wwwroot", "photos");

        // the database is one file, miko.db in the project folder. this makes it with all tables the first time.
        // a model change later? delete miko.db and start again
        db.Database.EnsureCreated();

        // the rows every page needs. only added when the table is empty, so nothing already there is changed
        if (!db.Lenses.Any())
        {
            // um per pixel on the full 3280 px photo: 0.43 um per pixel at 820 px wide for 40x (pi-camera/README.md)
            // works out to 0.107 at 3280. the others scale with the magnification. measure with a calibration slide later
            db.Lenses.AddRange(
                new Lens { Name = "20x objective", Magnification = 20, Na = 0.40, UmPerPx = 0.214 },
                new Lens { Name = "40x objective", Magnification = 40, Na = 0.65, UmPerPx = 0.107 },
                new Lens { Name = "100x objective", Magnification = 100, Na = 1.25, UmPerPx = 0.043 });
        }
        if (!db.Labels.Any())
        {
            // the same names the ML service sends back (LABEL_MAP in machine_learning/main.py)
            db.Labels.AddRange(
                new Label { Name = "Infected", Colour = "#E24A4A", UsedInTraining = true },
                new Label { Name = "Uninfected", Colour = "#40D992", UsedInTraining = true });
        }
        // the starch granule model sends "granule" (machine_learning/main.py). also added to an existing miko.db
        if (!db.Labels.Any(l => l.Name == "Granule"))
            db.Labels.Add(new Label { Name = "Granule", Colour = "#F2C94C", UsedInTraining = true });
        if (!db.BaseModels.Any())
        {
            db.BaseModels.Add(new BaseModel
            {
                Name = "YOLO malaria", Method = "YOLO", ModelFile = "best.pt", MinLabels = 50, IsDefault = true
            });
        }
        // a ready account on every laptop, so nobody has to sign up first: user / password.
        // only for the group's own laptops, not for anything on the internet
        if (!db.Users.Any(u => u.Username == "user"))
        {
            var user = new User { Username = "user", DisplayName = "user", CreatedAt = DateTime.UtcNow };
            user.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<User>().HashPassword(user, "password");
            db.Users.Add(user);
        }
        db.SaveChanges();

        // photos in the database without a file on this laptop: the repo was cloned again or the folder emptied
        var missing = db.Photos.Select(p => p.PhotoFile).AsEnumerable()
            .Count(file => !File.Exists(Path.Combine(photoFolder, file)));
        if (missing > 0)
            logger.LogWarning("{Count} photos in the database have no file in wwwroot/photos on this laptop. " +
                              "Scan shows them as \"file not on this laptop\"", missing);
    }

    // a user without a sample can't scan anything. the Scan page calls this to give them a first one
    public static async Task CreateStarterSampleAsync(MikoContext db, int userId)
    {
        var baseModel = await db.BaseModels.OrderByDescending(b => b.IsDefault).FirstAsync();
        var dataset = new Dataset { UserId = userId, BaseModel = baseModel, Name = "My first dataset", CreatedAt = DateTime.UtcNow };
        db.Samples.Add(new Sample
        {
            Dataset = dataset, Name = "Sample 1", Light = "LED", PreparedOn = DateOnly.FromDateTime(DateTime.Today)
        });
        await db.SaveChangesAsync();
    }
}

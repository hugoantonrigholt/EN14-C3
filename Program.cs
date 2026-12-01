using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.EntityFrameworkCore;
using Mikos_Lab.Data;
using Mikos_Lab.Services;

var builder = WebApplication.CreateBuilder(args);

// database (the connection string is called "Miko" in appsettings.json)
builder.Services.AddDbContext<MikoContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("Miko")));

// login with a cookie
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o => o.LoginPath = "/Account/SignIn");

// MVC pages + API controllers; every action needs login unless it has [AllowAnonymous]
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AuthorizeFilter()));

// where photos come from. Camera:Mode in appsettings.json: "Test" = the test folder, "Pi" = the Pi camera
if (builder.Configuration["Camera:Mode"] == "Pi")
{
    builder.Services.AddHttpClient<IPhotoSource, PiPhotoSource>(c =>
    {
        c.BaseAddress = new Uri(builder.Configuration["Camera:PiBaseUrl"]!);
        c.Timeout = TimeSpan.FromSeconds(15);
    });
}
else
{
    builder.Services.AddScoped<IPhotoSource, TestFolderPhotoSource>();
}

// the "take a photo" logic, used by the API and by the Scan page
builder.Services.AddScoped<PhotoService>();

// the connection to Ander's ML service; its address is MlService:BaseUrl in appsettings.json
builder.Services.AddHttpClient<IMlClient, MlClient>(c =>
{
    c.BaseAddress = new Uri(builder.Configuration["MlService:BaseUrl"]!);
    c.Timeout = TimeSpan.FromSeconds(60);
});

// Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(); // opens at /swagger
}

app.UseStaticFiles();   // wwwroot: css, js, images, saved photos
app.UseRouting();
app.UseAuthentication(); // who are you?
app.UseAuthorization();  // are you allowed?

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
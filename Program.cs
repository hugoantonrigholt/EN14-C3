using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.EntityFrameworkCore;
using Mikos_Lab.Data;
using Mikos_Lab.Services;

var builder = WebApplication.CreateBuilder(args);

// database (the connection string is called "Miko" in appsettings.json)
builder.Services.AddDbContext<MikoContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Miko")));

// login with a cookie
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o => o.LoginPath = "/Account/SignIn");

// MVC pages + API controllers
// TEMP: login check off. turn it back on = swap these two lines (every action then needs login unless it has [AllowAnonymous])
// builder.Services.AddControllersWithViews(o => o.Filters.Add(new AuthorizeFilter()));
builder.Services.AddControllersWithViews();

// where photos come from: the Pi camera, or the TestPhotos folder when no microscope is connected.
// both are always there, the Scan page picks per photo (see PhotoService.TakeAsync)
// which address Miko answers on (miko.local, or one of its cable addresses), see Services/PiLocator.cs
builder.Services.AddSingleton<PiLocator>();
builder.Services.AddHttpClient("pi-probe", c => c.Timeout = TimeSpan.FromSeconds(4));
builder.Services.AddHttpClient<PiPhotoSource>(c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddScoped<TestFolderPhotoSource>();

// the "Set up Miko" button: copies pi-camera/pi to the Pi over ssh and turns the camera server on
builder.Services.AddScoped<PiSetup>();

// the "take a photo" logic, used by the API and by the Scan page
builder.Services.AddScoped<PhotoService>();

// the connection to Ander's ML service; its address is MlService:BaseUrl in appsettings.json
builder.Services.AddHttpClient<IMlClient, MlClient>(c =>
{
    c.BaseAddress = new Uri(builder.Configuration["MlService:BaseUrl"]!);
    c.Timeout = TimeSpan.FromSeconds(60);
});
// starts that ML service together with the app (see Services/MlServiceStarter.cs)
builder.Services.AddHostedService<MlServiceStarter>();

// Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// sets up the database by itself: makes it, adds new migrations, adds lenses, labels and the base model when empty
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MikoContext>();
    DbInitializer.Run(db, app.Environment, app.Logger);
}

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
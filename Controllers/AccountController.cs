using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Mikos_Lab.Data;
using Mikos_Lab.Models;
using Mikos_Lab.ViewModels;

namespace Mikos_Lab.Controllers;

[AllowAnonymous] // everything else in the app requires login (see Program.cs)
public class AccountController : Controller
{
    private readonly MikoContext _db;
    private readonly PasswordHasher<User> _hasher = new();

    public AccountController(MikoContext db)
    {
        _db = db;
    }

    // ---------- Sign in ----------

    [HttpGet]
    public IActionResult SignIn()
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Home");
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SignIn(SignInViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == model.Username);

        // same message for "unknown user" and "wrong password", so nobody can find out which usernames exist
        var ok = user != null &&
                 _hasher.VerifyHashedPassword(user, user.PasswordHash, model.Password)
                     != PasswordVerificationResult.Failed;
        if (!ok)
        {
            ModelState.AddModelError(string.Empty, "Wrong username or password.");
            return View(model);
        }

        await LogInAsync(user!);
        return RedirectToAction("Index", "Home");
    }

    // ---------- Sign up ----------

    [HttpGet]
    public IActionResult SignUp()
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Home");
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SignUp(SignUpViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        if (await _db.Users.AnyAsync(u => u.Username == model.Username))
        {
            ModelState.AddModelError(nameof(model.Username), "This username is already taken.");
            return View(model);
        }

        var user = new User
        {
            Username = model.Username,
            DisplayName = model.Username, // the sign-up form has no display name field
            CreatedAt = DateTime.UtcNow
        };
        user.PasswordHash = _hasher.HashPassword(user, model.Password);

        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        await LogInAsync(user);
        return RedirectToAction("Index", "Home");
    }

    // ---------- Sign out ----------
    // named Logout because Controller already has a SignOut() method

    [HttpPost, ValidateAntiForgeryToken, Authorize]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(SignIn));
    }

    // ---------- helper ----------

    private async Task LogInAsync(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.UserId.ToString()), // other controllers read the user id from here
            new(ClaimTypes.Name, user.Username)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));
    }
}
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace Mikos_Lab.Controllers;

// Base class for the page controllers (Home, Scan, Label, Train, Measure).
// It gives them the id of the signed-in user.
public abstract class AppController : Controller
{
    // TEMP: while the login check is off (Program.cs), nobody signed in = user 1. back to the line below when it's on again
    // protected int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    protected int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "1");
}
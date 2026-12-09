using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace Mikos_Lab.Controllers;

// Base class for the page controllers (Home, Scan, Label, Train, Measure).
// It gives them the id of the signed-in user.
public abstract class AppController : Controller
{
    // always set: every page needs login (Program.cs), and signing in puts the user id in the cookie
    protected int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
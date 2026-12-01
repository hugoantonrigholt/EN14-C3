using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Mikos_Lab.DTOs;
using Mikos_Lab.Services;

namespace Mikos_Lab.Controllers;

[ApiController]
[Route("api/photos")]
public class PhotosController : ControllerBase
{
    private readonly PhotoService _photos;

    public PhotosController(PhotoService photos)
    {
        _photos = photos;
    }

    // POST /api/photos/take   body: { "sampleId": 1, "lensId": 3 }
    [HttpPost("take")]
    public async Task<ActionResult<PhotoDto>> Take(TakePhotoRequest request, CancellationToken ct)
    {
        // TEMP: login check is off (Program.cs), nobody signed in = user 1
        var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "1");
        var result = await _photos.TakeAsync(userId, request.SampleId, request.LensId, request.TestPhoto, ct);

        if (result.Status == TakePhotoStatus.Ok)
            return Created(result.Photo!.PhotoUrl, result.Photo);
        if (result.Status == TakePhotoStatus.SampleNotFound)
            return NotFound("Sample not found.");
        if (result.Status == TakePhotoStatus.LensNotFound)
            return NotFound("Lens not found.");
        return StatusCode(503, result.Message);
    }
}
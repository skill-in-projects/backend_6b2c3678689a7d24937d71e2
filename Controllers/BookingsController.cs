using Backend.Models;
using Backend.Services;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

[ApiController]
[Route("api/[controller]")]
public class BookingsController : ControllerBase
{
    private readonly BookingStore _store;

    public BookingsController(BookingStore store)
    {
        _store = store;
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateBookingRequest request)
    {
        var ownerName = request.OwnerName?.Trim() ?? "";
        var catName = request.CatName?.Trim() ?? "";
        if (ownerName.Length == 0 || catName.Length == 0)
        {
            return BadRequest(new { error = "Please enter your name and your cat's name." });
        }

        try
        {
            // The browser sends the visit time without a time zone, so it is stored as it was sent.
            var visitAt = DateTime.SpecifyKind(request.VisitAt, DateTimeKind.Unspecified);
            var booking = await _store.AddAsync(ownerName, catName, visitAt, request.Notes?.Trim() ?? "");
            return Ok(booking);
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return StatusCode(503, new { code = "database_resting", error = "This app is resting and will be back soon." });
        }
    }

    // With ?owner=name it lists that owner's bookings. Without it, the operator view gets every booking.
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? owner)
    {
        try
        {
            var ownerName = string.IsNullOrWhiteSpace(owner) ? null : owner.Trim();
            // Waiting bookings are the queue the operator watches; the queue itself is added in a later step.
            var bookings = await _store.ListAsync(ownerName);
            return Ok(bookings);
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return StatusCode(503, new { code = "database_resting", error = "This app is resting and will be back soon." });
        }
    }
}

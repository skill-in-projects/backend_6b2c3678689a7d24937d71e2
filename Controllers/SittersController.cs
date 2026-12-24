using Backend.Models;
using Backend.Services;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SittersController : ControllerBase
{
    private readonly SitterStore _sitters;
    private readonly ReviewStore _reviews;

    public SittersController(SitterStore sitters, ReviewStore reviews)
    {
        _sitters = sitters;
        _reviews = reviews;
    }

    // All sitters, or only those in a city (?city=Lisbon, any case, partial match).
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? city)
    {
        try
        {
            return Ok(await _sitters.ListAsync(city));
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return Resting();
        }
    }

    // One sitter's details.
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        try
        {
            var sitter = await _sitters.GetAsync(id);
            if (sitter is null)
            {
                return NotFound(new { error = "That sitter was not found." });
            }
            return Ok(sitter);
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return Resting();
        }
    }

    // The reviews left for one sitter, newest first.
    [HttpGet("{id:int}/reviews")]
    public async Task<IActionResult> ListReviews(int id)
    {
        try
        {
            return Ok(await _reviews.ListForSitterAsync(id));
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return Resting();
        }
    }

    // Saves one owner's rating (1 to 5) and comment for one sitter.
    [HttpPost("{id:int}/reviews")]
    public async Task<IActionResult> CreateReview(int id, [FromBody] CreateReviewRequest request)
    {
        var ownerName = request.OwnerName?.Trim() ?? "";
        var comment = request.Comment?.Trim() ?? "";
        if (ownerName.Length == 0)
        {
            return BadRequest(new { error = "Please enter your name." });
        }
        if (request.Rating < 1 || request.Rating > 5)
        {
            return BadRequest(new { error = "Please pick a rating from 1 to 5." });
        }
        if (comment.Length > 1000)
        {
            return BadRequest(new { error = "Please keep the comment under 1000 characters." });
        }

        try
        {
            if (await _sitters.GetAsync(id) is null)
            {
                return NotFound(new { error = "That sitter was not found." });
            }
            var review = await _reviews.AddAsync(ownerName, request.Rating, comment, id);
            return Ok(review);
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return Resting();
        }
    }

    private IActionResult Resting() =>
        StatusCode(503, new { code = "database_resting", error = "This app is resting and will be back soon." });
}

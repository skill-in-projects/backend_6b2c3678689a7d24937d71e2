using Backend.Models;
using Backend.Services;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ReviewsController : ControllerBase
{
    private readonly ReviewStore _store;

    public ReviewsController(ReviewStore store)
    {
        _store = store;
    }

    // All reviews, newest first.
    [HttpGet]
    public async Task<IActionResult> List()
    {
        try
        {
            return Ok(await _store.ListAsync());
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return StatusCode(503, new { code = "database_resting", error = "This app is resting and will be back soon." });
        }
    }

    // Saves one owner's rating (1 to 5) and comment.
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateReviewRequest request)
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
            var review = await _store.AddAsync(ownerName, request.Rating, comment);
            return Ok(review);
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return StatusCode(503, new { code = "database_resting", error = "This app is resting and will be back soon." });
        }
    }

    // Deletes one review by its number.
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            if (await _store.DeleteAsync(id))
            {
                return NoContent();
            }
            return NotFound(new { error = "That review was not found." });
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return StatusCode(503, new { code = "database_resting", error = "This app is resting and will be back soon." });
        }
    }
}

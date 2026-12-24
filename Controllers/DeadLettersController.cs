using Backend.Services;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

[ApiController]
[Route("api/[controller]")]
public class DeadLettersController : ControllerBase
{
    private readonly DeadLetterStore _deadLetters;
    private readonly BookingStore _bookings;
    private readonly PaymentStore _payments;

    public DeadLettersController(DeadLetterStore deadLetters, BookingStore bookings, PaymentStore payments)
    {
        _deadLetters = deadLetters;
        _bookings = bookings;
        _payments = payments;
    }

    // The jobs the worker gave up on, with their tries, the last answer and the money already captured.
    [HttpGet]
    public async Task<IActionResult> List()
    {
        try
        {
            return Ok(await _deadLetters.ListAsync());
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return StatusCode(503, new { code = "database_resting", error = "This app is resting and will be back soon." });
        }
    }

    // Puts the job back in its queue to be tried again.
    [HttpPost("{id:int}/retry")]
    public async Task<IActionResult> Retry(int id)
    {
        try
        {
            var job = await _deadLetters.GetAsync(id);
            if (job is null || job.Status != "open")
            {
                return BadRequest(new { error = "This job is no longer waiting for a decision." });
            }

            if (job.Kind == "booking")
            {
                await _bookings.ReopenAsync(job.SourceId);
            }
            else
            {
                await _payments.ReopenAsync(job.SourceId);
            }
            await _deadLetters.SetStatusAsync(id, "retried");
            return Ok(new { message = "Sent back to the queue." });
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return StatusCode(503, new { code = "database_resting", error = "This app is resting and will be back soon." });
        }
    }

    // Closes the job without trying again. It stays in the list as closed.
    [HttpPost("{id:int}/close")]
    public async Task<IActionResult> Close(int id)
    {
        try
        {
            var job = await _deadLetters.GetAsync(id);
            if (job is null || job.Status != "open")
            {
                return BadRequest(new { error = "This job is no longer waiting for a decision." });
            }

            await _deadLetters.SetStatusAsync(id, "closed");
            return Ok(new { message = "Closed." });
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return StatusCode(503, new { code = "database_resting", error = "This app is resting and will be back soon." });
        }
    }
}

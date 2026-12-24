using Backend.Models;

namespace Backend.Services;

// Takes waiting bookings one at a time, oldest first, and checks each one with the sitter's calendar.
// It runs in the background, so the Book button never waits for it.
public class BookingJobWorker : BackgroundService
{
    private const int MaxTries = 4;

    private readonly BookingStore _store;
    private readonly StandInSitterCalendar _calendar;
    private readonly PaymentStore _payments;
    private readonly DeadLetterStore _deadLetters;
    private readonly ILogger<BookingJobWorker> _logger;

    public BookingJobWorker(BookingStore store, StandInSitterCalendar calendar, PaymentStore payments, DeadLetterStore deadLetters, ILogger<BookingJobWorker> logger)
    {
        _store = store;
        _calendar = calendar;
        _payments = payments;
        _deadLetters = deadLetters;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var job = await _store.ClaimNextWaitingAsync();
                if (job is null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                    continue;
                }

                await CheckWithRetriesAsync(job, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Booking worker hit an error");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    // Tries the calendar up to MaxTries times, waiting 2, 4, then 8 seconds between tries.
    // A booking that is confirmed also gets its payment queued.
    private async Task CheckWithRetriesAsync(Booking job, CancellationToken stoppingToken)
    {
        for (var attempt = 1; attempt <= MaxTries; attempt++)
        {
            await _store.UpdateStatusAsync(job.Id, "in_progress", attempt, "");
            try
            {
                var result = await _calendar.BookAsync(job.Id, job.VisitAt);
                await _store.UpdateStatusAsync(job.Id, result.Accepted ? "done" : "rejected", attempt, result.Note);
                if (result.Accepted)
                {
                    // A visit that is booked gets its charge queued.
                    await _payments.EnqueueAsync(job.Id, job.OwnerName);
                }
                return;
            }
            catch (StandInSitterCalendar.UnavailableException)
            {
                if (attempt == MaxTries)
                {
                    const string note = "Could not confirm. The sitter's calendar did not answer after 4 tries.";
                    await _store.UpdateStatusAsync(job.Id, "failed", attempt, note);
                    // The worker gives up here, so the job goes to the list for a person to decide.
                    await _deadLetters.AddAsync("booking", job.Id, job.OwnerName, attempt, note);
                    return;
                }

                await _store.UpdateStatusAsync(job.Id, "retrying", attempt, "The sitter's calendar did not answer. Trying again.");
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)), stoppingToken);
            }
        }
    }
}

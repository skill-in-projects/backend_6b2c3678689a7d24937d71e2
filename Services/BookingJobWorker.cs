namespace Backend.Services;

// Takes waiting bookings one at a time, oldest first, and checks each one with the sitter's calendar.
// It runs in the background, so the Book button never waits for it.
public class BookingJobWorker : BackgroundService
{
    private readonly BookingStore _store;
    private readonly StandInSitterCalendar _calendar;
    private readonly ILogger<BookingJobWorker> _logger;

    public BookingJobWorker(BookingStore store, StandInSitterCalendar calendar, ILogger<BookingJobWorker> logger)
    {
        _store = store;
        _calendar = calendar;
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

                var result = await _calendar.BookAsync(job.Id, job.VisitAt);
                await _store.FinishAsync(job.Id, result.Accepted ? "done" : "rejected", result.Note);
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
}

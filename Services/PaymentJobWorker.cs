namespace Backend.Services;

// Takes payment jobs one at a time and sends each charge to the stand-in payment provider.
// It runs in the background, so the booking page never waits for a charge.
public class PaymentJobWorker : BackgroundService
{
    private readonly PaymentStore _store;
    private readonly StandInPaymentProvider _provider;
    private readonly ILogger<PaymentJobWorker> _logger;

    public PaymentJobWorker(PaymentStore store, StandInPaymentProvider provider, ILogger<PaymentJobWorker> logger)
    {
        _store = store;
        _provider = provider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var job = await _store.ClaimNextAsync();
                if (job is null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                    continue;
                }

                try
                {
                    var result = await _provider.ChargeAsync(job.BookingId, job.OwnerName, job.AmountCents);
                    await _store.MarkDoneAsync(job.Id, result.AlreadyCharged
                        ? "Already charged earlier, so nothing was charged again."
                        : "Charged.");
                }
                catch (StandInPaymentProvider.ReplyLostException)
                {
                    // The worker stops here. The job stays in progress until its lease runs out, then comes back.
                    await _store.NoteAsync(job.Id, "The provider's reply was lost. The job comes back when its 30 second lease ends.");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Payment worker hit an error");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }
}

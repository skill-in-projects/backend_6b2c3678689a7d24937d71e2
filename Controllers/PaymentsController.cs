using Backend.Services;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PaymentsController : ControllerBase
{
    private readonly PaymentStore _store;
    private readonly StandInPaymentProvider _provider;

    public PaymentsController(PaymentStore store, StandInPaymentProvider provider)
    {
        _store = store;
        _provider = provider;
    }

    // The payment jobs, the provider's ledger, and the totals: owed by every job, and captured by the provider.
    [HttpGet]
    public async Task<IActionResult> Overview()
    {
        try
        {
            var jobs = await _store.ListJobsAsync();
            var ledger = await _store.LedgerAsync();
            var (owed, captured) = await _store.TotalsAsync();
            return Ok(new { jobs, ledger, owedCents = owed, capturedCents = captured });
        }
        catch (Exception ex) when (DatabaseLimit.IsExceeded(ex))
        {
            return StatusCode(503, new { code = "database_resting", error = "This app is resting and will be back soon." });
        }
    }

    // Test switch for the operator: the next charge takes the money, then its reply is lost and the worker stops.
    [HttpPost("stop-after-next-capture")]
    public IActionResult StopAfterNextCapture()
    {
        _provider.StopAfterNextCapture();
        return Ok(new { message = "The next charge will lose its reply after the money is taken." });
    }

    // Test switch for the operator: the next charge is refused and nothing is taken.
    [HttpPost("decline-next-charge")]
    public IActionResult DeclineNextCharge()
    {
        _provider.DeclineNextCharge();
        return Ok(new { message = "The next charge will be refused." });
    }
}

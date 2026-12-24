using Npgsql;

namespace Backend.Services;

// A stand-in for a payment provider. It keeps its own ledger, one row per charge key.
// Like a real provider, a charge with a key it has already seen does not charge again.
public class StandInPaymentProvider
{
    private readonly PaymentStore _store;
    private volatile bool _stopAfterNextCapture;
    private volatile bool _declineNextCharge;

    public StandInPaymentProvider(PaymentStore store)
    {
        _store = store;
    }

    public record ChargeResult(bool AlreadyCharged);

    // Thrown when the provider took the money but its reply never reached the worker.
    public class ReplyLostException : Exception
    {
    }

    // Thrown when the provider refuses the charge. Nothing is taken.
    public class DeclinedException : Exception
    {
    }

    // Test switch for the operator: the next charge that takes money loses its reply, and the worker stops there.
    public void StopAfterNextCapture()
    {
        _stopAfterNextCapture = true;
    }

    // Test switch for the operator: the next charge is refused and nothing is taken.
    public void DeclineNextCharge()
    {
        _declineNextCharge = true;
    }

    public async Task<ChargeResult> ChargeAsync(int bookingId, string ownerName, int amountCents)
    {
        // The stand-in takes a moment, like a real provider.
        await Task.Delay(TimeSpan.FromSeconds(2));

        if (_declineNextCharge)
        {
            _declineNextCharge = false;
            throw new DeclinedException();
        }

        var chargeKey = $"booking-{bookingId}";
        await using var conn = await _store.OpenAsync();
        const string sql = """
            INSERT INTO public.stand_in_payment_ledger (charge_key, booking_id, owner_name, amount_cents)
            VALUES (@key, @booking, @owner, @amount)
            ON CONFLICT (charge_key) DO NOTHING;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("key", chargeKey);
        cmd.Parameters.AddWithValue("booking", bookingId);
        cmd.Parameters.AddWithValue("owner", ownerName);
        cmd.Parameters.AddWithValue("amount", amountCents);
        var captured = await cmd.ExecuteNonQueryAsync() == 1;

        if (captured && _stopAfterNextCapture)
        {
            _stopAfterNextCapture = false;
            throw new ReplyLostException();
        }
        return new ChargeResult(!captured);
    }
}

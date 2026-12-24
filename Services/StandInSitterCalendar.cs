namespace Backend.Services;

// A stand-in for the sitter's real calendar. Each call takes 4 seconds,
// and the calendar takes only one booking per visit time.
// About 1 call in 3 fails, and during an outage every call fails.
public class StandInSitterCalendar
{
    private readonly BookingStore _store;
    private DateTime _outageUntil = DateTime.MinValue;

    public StandInSitterCalendar(BookingStore store)
    {
        _store = store;
    }

    public record CalendarResult(bool Accepted, string Note);

    public class UnavailableException : Exception
    {
    }

    public void StartOutage(TimeSpan length)
    {
        _outageUntil = DateTime.UtcNow + length;
    }

    public async Task<CalendarResult> BookAsync(int jobId, DateTime visitAt)
    {
        await Task.Delay(TimeSpan.FromSeconds(4));

        var down = DateTime.UtcNow < _outageUntil || Random.Shared.Next(3) == 0;
        if (down)
        {
            throw new UnavailableException();
        }

        var reserved = await _store.ReserveSlotAsync(jobId, visitAt);
        return reserved
            ? new CalendarResult(true, "Confirmed by the stand-in sitter calendar.")
            : new CalendarResult(false, "That visit time is already taken.");
    }
}

namespace Backend.Services;

// A stand-in for the sitter's real calendar. Each call takes 4 seconds,
// and the calendar takes only one booking per visit time.
public class StandInSitterCalendar
{
    private readonly BookingStore _store;

    public StandInSitterCalendar(BookingStore store)
    {
        _store = store;
    }

    public record CalendarResult(bool Accepted, string Note);

    public async Task<CalendarResult> BookAsync(int jobId, DateTime visitAt)
    {
        await Task.Delay(TimeSpan.FromSeconds(4));

        var reserved = await _store.ReserveSlotAsync(jobId, visitAt);
        return reserved
            ? new CalendarResult(true, "Confirmed by the stand-in sitter calendar.")
            : new CalendarResult(false, "That visit time is already taken.");
    }
}

namespace Backend.Models;

public class Booking
{
    public int Id { get; set; }
    public string OwnerName { get; set; } = "";
    public string CatName { get; set; } = "";
    public DateTime VisitAt { get; set; }
    public string Notes { get; set; } = "";
    public string Status { get; set; } = "";
    public string ResultNote { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public int Attempts { get; set; }
}

public record CreateBookingRequest(string? OwnerName, string? CatName, DateTime VisitAt, string? Notes);

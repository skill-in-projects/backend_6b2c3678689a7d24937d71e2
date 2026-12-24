namespace Backend.Models;

// A booking or payment that the worker gave up on. SourceId is the booking's id.
public class DeadLetterJob
{
    public int Id { get; set; }
    public string Kind { get; set; } = "";
    public int SourceId { get; set; }
    public string OwnerName { get; set; } = "";
    public int Attempts { get; set; }
    public string LastAnswer { get; set; } = "";
    public string Status { get; set; } = "";
    public long CapturedCents { get; set; }
    public DateTime CreatedAt { get; set; }
}

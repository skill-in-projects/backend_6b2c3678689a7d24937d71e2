namespace Backend.Models;

public class PaymentJob
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public string OwnerName { get; set; } = "";
    public int AmountCents { get; set; }
    public string Status { get; set; } = "";
    public int Attempts { get; set; }
    public string ResultNote { get; set; } = "";
    public DateTime? LeaseUntil { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class LedgerEntry
{
    public string ChargeKey { get; set; } = "";
    public int BookingId { get; set; }
    public string OwnerName { get; set; } = "";
    public int AmountCents { get; set; }
    public DateTime CreatedAt { get; set; }
}

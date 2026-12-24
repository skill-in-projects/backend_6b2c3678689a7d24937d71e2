namespace Backend.Models;

// A rating (1 to 5) and a comment that an owner leaves for the sitter.
public class SitterReview
{
    public int Id { get; set; }
    public string OwnerName { get; set; } = "";
    public int Rating { get; set; }
    public string Comment { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public record CreateReviewRequest(string? OwnerName, int Rating, string? Comment);

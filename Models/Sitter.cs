namespace Backend.Models;

// A sitter that owners can look at: name, city, price per visit and a short bio.
public class Sitter
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public int PricePerVisit { get; set; }
    public string Bio { get; set; } = "";
}

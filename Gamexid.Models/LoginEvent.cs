namespace Gamexid.Models;

public class LoginEvent
{
    public long Id { get; set; }
    public int? UserId { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public required string Ip { get; set; }
    public required string Outcome { get; set; }
}

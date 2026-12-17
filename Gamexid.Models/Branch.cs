using System.ComponentModel.DataAnnotations;

namespace Gamexid.Models;

public class Branch
{
    public int Id { get; set; }
    [MaxLength(20)] public required string Code { get; set; }
    [MaxLength(120)] public required string Name { get; set; }
    [MaxLength(200)] public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
}

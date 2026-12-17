using System.ComponentModel.DataAnnotations;

namespace Gamexid.Models;

public class User
{
    public int Id { get; set; }
    [MaxLength(120)] public required string FullName { get; set; }
    [MaxLength(160)] public required string Username { get; set; }
    [MaxLength(100)] public required string PasswordHash { get; set; }
    public UserRole Role { get; set; } = UserRole.Operator;
    public int? BranchId { get; set; }
    public bool IsActive { get; set; } = true;
    public bool Confirmed { get; set; }
    public int Failures { get; set; }
    public DateTime? LockedUntil { get; set; }
    [MaxLength(64)] public string? Challenge { get; set; }
    public DateTime? CodeExpiry { get; set; }
    public int Attempts { get; set; }
    public string? ProtectedTotp { get; set; }
    public long LastStep { get; set; }
    public Guid SessionVersion { get; set; }
    [ConcurrencyCheck] public Guid Revision { get; set; }
}

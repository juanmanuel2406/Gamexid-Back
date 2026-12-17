using System.ComponentModel.DataAnnotations;

namespace Gamexid.Models;

public class Product
{
    public int Id { get; set; }
    [MaxLength(40)] public required string Sku { get; set; }
    [MaxLength(180)] public required string Name { get; set; }
    [MaxLength(20)] public required string Ean { get; set; }
    public bool RequiresSerialNumber { get; set; }
    public bool IsActive { get; set; } = true;
}

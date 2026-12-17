using System.ComponentModel.DataAnnotations;

namespace Gamexid.Models;

public class OrderItem
{
    public int Id { get; set; }
    public Guid OrderId { get; set; }
    public int ProductId { get; set; }
    [MaxLength(20)] public string Ean { get; set; } = "";
    [MaxLength(40)] public string Sku { get; set; } = "";
    [MaxLength(180)] public string Name { get; set; } = "";
    public int Expected { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal? Total { get; set; }
    [MaxLength(3)] public string? Currency { get; set; }
    public ICollection<SerializedUnit> Serials { get; set; } = new List<SerializedUnit>();
}

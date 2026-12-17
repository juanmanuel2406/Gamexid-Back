using System.ComponentModel.DataAnnotations;

namespace Gamexid.Models;

public class Order
{
    public Guid Id { get; set; }
    [MaxLength(100)] public string Reference { get; set; } = "";
    public int BranchId { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime Created { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "Pending";
    [MaxLength(255)] public string FileName { get; set; } = "";
    [MaxLength(64)] public string RequestHash { get; set; } = "";
    public Guid Version { get; set; } = Guid.NewGuid();
    public ICollection<OrderItem> Lines { get; set; } = new List<OrderItem>();
}

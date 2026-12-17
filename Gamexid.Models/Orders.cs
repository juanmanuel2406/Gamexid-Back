using System.ComponentModel.DataAnnotations;

namespace Gamexid.Models;

public record CreateOrderDto(Guid Id, [Required, MaxLength(100)] string Reference, int BranchId, DateTime Created,
    [MaxLength(255)] string? FileName, [MinLength(1), MaxLength(100)] CreateOrderLineDto[] Lines);
public record CreateOrderLineDto(string Ean, string? Sku, string Name, int Expected,
    decimal? UnitPrice, decimal? Total, string? Currency);
public record SaveSerialDto(int OrderItemId, string Serial);
public record SerialResponseDto(int Id, string Serial, string Status, DateTime ScannedDate);
public record OrderLineResponseDto(int Id, int ProductId, string Ean, string Sku, string Name, int Expected,
    int Received, decimal? UnitPrice, decimal? Total, string? Currency, SerialResponseDto[] Serials);
public record OrderResponseDto(Guid Id, string Reference, int BranchId, DateTime Created,
    string FileName, string Status, OrderLineResponseDto[] Lines);
public record OrderPageDto(OrderResponseDto[] Items, int Total, int Page, int PageSize);

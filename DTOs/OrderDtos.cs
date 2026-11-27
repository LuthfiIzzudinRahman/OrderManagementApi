using System.ComponentModel.DataAnnotations;

namespace OrderManagementApi.DTOs;

public sealed class CreateOrderRequest
{
    [Range(1, int.MaxValue)] public int CustomerId { get; set; }
    [Required, MinLength(1)] public List<CreateOrderItemRequest> Items { get; set; } = [];
    [Required, MaxLength(500)] public string ShippingAddress { get; set; } = string.Empty;
}
public sealed class CreateOrderItemRequest
{
    [Range(1, int.MaxValue)] public int ProductId { get; set; }
    [Range(1, 100000)] public int Quantity { get; set; }
}
public sealed class UpdateOrderStatusRequest { [Required] public string Status { get; set; } = string.Empty; }
public sealed record OrderItemResponse(int ProductId, int Quantity, decimal UnitPrice, decimal Subtotal);
public sealed record OrderResponse(Guid Id, int CustomerId, string ShippingAddress, string Status, decimal TotalAmount, DateTime CreatedAtUtc, IReadOnlyList<OrderItemResponse> Items);
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount, int TotalPages);
public sealed record ApiError(string Code, string Message, string? CorrelationId = null, object? Details = null);

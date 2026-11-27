namespace OrderManagementApi.Entities;

public sealed class Order
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int CustomerId { get; set; }
    public string ShippingAddress { get; set; } = string.Empty;
    public string Status { get; set; } = OrderStatuses.Pending;
    public decimal TotalAmount { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = [];
    public List<OrderItem> Items { get; set; } = [];
}

public static class OrderStatuses
{
    public const string Pending = "Pending";
    public const string Confirmed = "Confirmed";
    public const string Shipped = "Shipped";
    public const string Delivered = "Delivered";
    public const string Cancelled = "Cancelled";

    public static bool IsValidTransition(string current, string next) => (current, next) switch
    {
        (Pending, Confirmed or Cancelled) => true,
        (Confirmed, Shipped or Cancelled) => true,
        (Shipped, Delivered) => true,
        _ => false
    };
}

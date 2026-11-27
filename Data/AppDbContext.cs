using Microsoft.EntityFrameworkCore;
using OrderManagementApi.Entities;

namespace OrderManagementApi.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Product>(e => { e.Property(x => x.Name).HasMaxLength(200).IsRequired(); e.Property(x => x.Price).HasPrecision(18,2); e.ToTable(t => t.HasCheckConstraint("CK_Products_Stock_NonNegative", "[StockQuantity] >= 0")); });
        model.Entity<Order>(e => { e.Property(x => x.Status).HasMaxLength(20).IsRequired(); e.Property(x => x.ShippingAddress).HasMaxLength(500).IsRequired(); e.Property(x => x.TotalAmount).HasPrecision(18,2); e.Property(x => x.RowVersion).IsRowVersion(); e.HasMany(x => x.Items).WithOne(x => x.Order!).HasForeignKey(x => x.OrderId); e.HasIndex(x => new { x.CustomerId, x.CreatedAtUtc }); });
        model.Entity<OrderItem>(e => e.Property(x => x.UnitPrice).HasPrecision(18,2));
        model.Entity<IdempotencyRecord>(e => { e.HasIndex(x => x.Key).IsUnique(); e.Property(x => x.Key).HasMaxLength(200); e.Property(x => x.RequestHash).HasMaxLength(64); });
    }
}

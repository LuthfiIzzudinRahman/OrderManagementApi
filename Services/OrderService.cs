
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OrderManagementApi.Data;
using OrderManagementApi.DTOs;
using OrderManagementApi.Entities;

namespace OrderManagementApi.Services;

public sealed class OrderException(string code, string message, int statusCode)
    : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IOrderService
{
    Task<OrderResponse> CreateAsync(CreateOrderRequest request, string idempotencyKey, CancellationToken ct);
    Task<OrderResponse> GetAsync(Guid id, CancellationToken ct);
    Task<PagedResponse<OrderResponse>> ListAsync(string? status, int? customerId, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct);
    Task<OrderResponse> UpdateStatusAsync(Guid id, string status, CancellationToken ct);
    Task<OrderResponse> CancelAsync(Guid id, CancellationToken ct);
}

public sealed class OrderService(AppDbContext db, ILogger<OrderService> logger) : IOrderService
{
    public async Task<OrderResponse> CreateAsync(
        CreateOrderRequest request,
        string idempotencyKey,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            throw new OrderException("IDEMPOTENCY_KEY_REQUIRED", "Header Idempotency-Key wajib diisi.", 400);

        if (idempotencyKey.Length > 200)
            throw new OrderException("INVALID_IDEMPOTENCY_KEY", "Idempotency-Key maksimal 200 karakter.", 400);

        if (request.Items is null || request.Items.Count == 0)
            throw new OrderException("ORDER_ITEMS_REQUIRED", "Order harus memiliki minimal satu item.", 400);

        if (string.IsNullOrWhiteSpace(request.ShippingAddress))
            throw new OrderException("SHIPPING_ADDRESS_REQUIRED", "Shipping address wajib diisi.", 400);

        var normalized = request.Items
            .GroupBy(x => x.ProductId)
            .Select(g => new
            {
                ProductId = g.Key,
                Quantity = g.Sum(x => x.Quantity)
            })
            .OrderBy(x => x.ProductId)
            .ToList();

        if (normalized.Any(x => x.Quantity <= 0))
            throw new OrderException("INVALID_QUANTITY", "Total quantity tidak valid.", 400);

        var canonical = JsonSerializer.Serialize(new
        {
            request.CustomerId,
            Items = normalized,
            ShippingAddress = request.ShippingAddress.Trim()
        });

        var hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        try
        {
            var existing = await db.IdempotencyRecords
                .AsNoTracking()
                .SingleOrDefaultAsync(x => x.Key == idempotencyKey, ct);

            if (existing is not null)
            {
                await tx.RollbackAsync(ct);

                if (existing.RequestHash != hash)
                    throw new OrderException(
                        "IDEMPOTENCY_KEY_REUSED",
                        "Idempotency-Key sudah digunakan untuk payload berbeda.",
                        409);

                if (existing.OrderId is null)
                    throw new OrderException(
                        "REQUEST_IN_PROGRESS",
                        "Request dengan key ini sedang diproses. Coba lagi.",
                        409);

                return await GetAsync(existing.OrderId.Value, ct);
            }

            var record = new IdempotencyRecord
            {
                Key = idempotencyKey,
                RequestHash = hash
            };

            db.IdempotencyRecords.Add(record);

            // Simpan record terlebih dahulu.
            // Unique index melindungi penggunaan key yang sama.
            await db.SaveChangesAsync(ct);

            var order = new Order
            {
                CustomerId = request.CustomerId,
                ShippingAddress = request.ShippingAddress.Trim(),
                Status = OrderStatuses.Pending
            };

            foreach (var line in normalized)
            {
                var product = await db.Products
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == line.ProductId, ct)
                    ?? throw new OrderException(
                        "PRODUCT_NOT_FOUND",
                        $"Product {line.ProductId} tidak ditemukan.",
                        404);

                // Atomic conditional update untuk mencegah overselling.
                var affected = await db.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE Products SET StockQuantity = StockQuantity - {line.Quantity} WHERE Id = {line.ProductId} AND StockQuantity >= {line.Quantity}",
                    ct);

                if (affected != 1)
                    throw new OrderException(
                        "INSUFFICIENT_STOCK",
                        $"Stock product {product.Name} tidak mencukupi.",
                        409);

                order.Items.Add(new OrderItem
                {
                    ProductId = line.ProductId,
                    Quantity = line.Quantity,
                    UnitPrice = product.Price
                });

                order.TotalAmount += product.Price * line.Quantity;
            }

            db.Orders.Add(order);

            // PENTING:
            // Simpan Order terlebih dahulu agar order.Id sudah dihasilkan SQL Server.
            await db.SaveChangesAsync(ct);

            // Sekarang OrderId sudah valid untuk Foreign Key.
            record.OrderId = order.Id;

            await db.SaveChangesAsync(ct);

            await tx.CommitAsync(ct);

            logger.LogInformation(
                "Order {OrderId} created for customer {CustomerId}",
                order.Id,
                order.CustomerId);

            return ToResponse(order);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();

            var existing = await db.IdempotencyRecords
                .AsNoTracking()
                .SingleOrDefaultAsync(x => x.Key == idempotencyKey, ct);

            if (existing is null)
                throw;

            if (existing.RequestHash != hash)
                throw new OrderException(
                    "IDEMPOTENCY_KEY_REUSED",
                    "Idempotency-Key sudah digunakan untuk payload berbeda.",
                    409);

            if (existing.OrderId is null)
                throw new OrderException(
                    "REQUEST_IN_PROGRESS",
                    "Request dengan key ini sedang diproses. Coba lagi.",
                    409);

            return await GetAsync(existing.OrderId.Value, ct);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<OrderResponse> GetAsync(Guid id, CancellationToken ct)
    {
        var order = await db.Orders
            .AsNoTracking()
            .Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new OrderException(
                "ORDER_NOT_FOUND",
                "Order tidak ditemukan.",
                404);

        return ToResponse(order);
    }

    public async Task<PagedResponse<OrderResponse>> ListAsync(
        string? status,
        int? customerId,
        DateTime? from,
        DateTime? to,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        if (page < 1 || pageSize < 1 || pageSize > 100)
            throw new OrderException(
                "INVALID_PAGINATION",
                "Page minimal 1 dan pageSize antara 1 sampai 100.",
                400);

        if (from.HasValue && to.HasValue && from > to)
            throw new OrderException(
                "INVALID_DATE_RANGE",
                "Tanggal awal tidak boleh melewati tanggal akhir.",
                400);

        var query = db.Orders
            .AsNoTracking()
            .Include(x => x.Items)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(x => x.Status == status);

        if (customerId.HasValue)
            query = query.Where(x => x.CustomerId == customerId.Value);

        if (from.HasValue)
            query = query.Where(x => x.CreatedAtUtc >= from.Value.ToUniversalTime());

        if (to.HasValue)
            query = query.Where(x => x.CreatedAtUtc <= to.Value.ToUniversalTime());

        var count = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new(
            items.Select(ToResponse).ToList(),
            page,
            pageSize,
            count,
            (int)Math.Ceiling(count / (double)pageSize));
    }

    public async Task<OrderResponse> UpdateStatusAsync(
        Guid id,
        string status,
        CancellationToken ct)
    {
        var validStatuses = new[]
        {
            OrderStatuses.Pending,
            OrderStatuses.Confirmed,
            OrderStatuses.Shipped,
            OrderStatuses.Delivered,
            OrderStatuses.Cancelled
        };

        if (string.IsNullOrWhiteSpace(status) ||
            !validStatuses.Contains(status.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            throw new OrderException(
                "INVALID_STATUS",
                "Status order tidak dikenal.",
                400);
        }

        status = validStatuses.First(
            x => x.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase));

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        try
        {
            var order = await db.Orders
                .Include(x => x.Items)
                .SingleOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new OrderException(
                    "ORDER_NOT_FOUND",
                    "Order tidak ditemukan.",
                    404);

            if (status == OrderStatuses.Cancelled)
                throw new OrderException(
                    "USE_CANCEL_ENDPOINT",
                    "Gunakan endpoint cancel agar stock dikembalikan.",
                    400);

            if (!OrderStatuses.IsValidTransition(order.Status, status))
                throw new OrderException(
                    "INVALID_STATUS_TRANSITION",
                    $"Transisi {order.Status} ke {status} tidak diizinkan.",
                    409);

            order.Status = status;
            order.UpdatedAtUtc = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return ToResponse(order);
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();

            throw new OrderException(
                "ORDER_CONCURRENCY_CONFLICT",
                "Order telah diubah oleh admin lain. Refresh data lalu coba lagi.",
                409);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<OrderResponse> CancelAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        try
        {
            var order = await db.Orders
                .Include(x => x.Items)
                .SingleOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new OrderException(
                    "ORDER_NOT_FOUND",
                    "Order tidak ditemukan.",
                    404);

            if (order.Status is not (OrderStatuses.Pending or OrderStatuses.Confirmed))
                throw new OrderException(
                    "ORDER_CANNOT_BE_CANCELLED",
                    "Order hanya dapat dibatalkan saat Pending atau Confirmed.",
                    409);

            foreach (var item in order.Items)
            {
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE Products SET StockQuantity = StockQuantity + {item.Quantity} WHERE Id = {item.ProductId}",
                    ct);
            }

            order.Status = OrderStatuses.Cancelled;
            order.UpdatedAtUtc = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            logger.LogInformation(
                "Order {OrderId} cancelled and stock restored",
                order.Id);

            return ToResponse(order);
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();

            throw new OrderException(
                "ORDER_CONCURRENCY_CONFLICT",
                "Order telah diproses oleh admin lain. Refresh data lalu coba lagi.",
                409);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private static OrderResponse ToResponse(Order x) =>
        new(
            x.Id,
            x.CustomerId,
            x.ShippingAddress,
            x.Status,
            x.TotalAmount,
            x.CreatedAtUtc,
            x.Items.Select(i =>
                new OrderItemResponse(
                    i.ProductId,
                    i.Quantity,
                    i.UnitPrice,
                    i.UnitPrice * i.Quantity)).ToList());

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException sql &&
        (sql.Number == 2601 || sql.Number == 2627);
}

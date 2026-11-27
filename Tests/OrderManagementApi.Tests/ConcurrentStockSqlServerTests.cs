using Microsoft.Data.SqlClient;
using Xunit;

namespace OrderManagementApi.Tests;

public sealed class ConcurrentStockSqlServerTests
{
    [Fact]
    public async Task Two_concurrent_orders_cannot_deduct_more_than_available_stock()
    {
        var connectionString = Environment.GetEnvironmentVariable("ORDER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // Set ORDER_TEST_CONNECTION to a disposable SQL Server test database to run this integration test.
            return;
        }

        var productId = Random.Shared.Next(100000, 200000);
        await using (var setup = new SqlConnection(connectionString))
        {
            await setup.OpenAsync();
            await using var cmd = setup.CreateCommand();
            cmd.CommandText = "SET IDENTITY_INSERT dbo.Products ON; INSERT INTO dbo.Products(Id, Name, StockQuantity, Price) VALUES (@id, N'Concurrency Test', 15, 1.00); SET IDENTITY_INSERT dbo.Products OFF;";
            cmd.Parameters.AddWithValue("@id", productId);
            await cmd.ExecuteNonQueryAsync();
        }

        async Task<bool> Deduct()
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE dbo.Products SET StockQuantity = StockQuantity - 10 WHERE Id = @id AND StockQuantity >= 10";
            command.Parameters.AddWithValue("@id", productId);
            return await command.ExecuteNonQueryAsync() == 1;
        }

        try
        {
            var results = await Task.WhenAll(Deduct(), Deduct());
            Assert.Single(results.Where(x => x));
            await using var verify = new SqlConnection(connectionString);
            await verify.OpenAsync();
            await using var query = verify.CreateCommand();
            query.CommandText = "SELECT StockQuantity FROM dbo.Products WHERE Id = @id";
            query.Parameters.AddWithValue("@id", productId);
            Assert.Equal(5, Convert.ToInt32(await query.ExecuteScalarAsync()));
        }
        finally
        {
            await using var cleanup = new SqlConnection(connectionString);
            await cleanup.OpenAsync();
            await using var delete = cleanup.CreateCommand();
            delete.CommandText = "DELETE FROM dbo.Products WHERE Id = @id";
            delete.Parameters.AddWithValue("@id", productId);
            await delete.ExecuteNonQueryAsync();
        }
    }
}

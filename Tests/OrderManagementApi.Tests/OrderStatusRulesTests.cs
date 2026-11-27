using OrderManagementApi.Entities;
using Xunit;

namespace OrderManagementApi.Tests;

public sealed class OrderStatusRulesTests
{
    [Theory]
    [InlineData("Pending", "Confirmed", true)]
    [InlineData("Pending", "Cancelled", true)]
    [InlineData("Confirmed", "Shipped", true)]
    [InlineData("Confirmed", "Cancelled", true)]
    [InlineData("Shipped", "Delivered", true)]
    [InlineData("Delivered", "Cancelled", false)]
    [InlineData("Cancelled", "Pending", false)]
    [InlineData("Shipped", "Confirmed", false)]
    public void Only_declared_status_transitions_are_allowed(string current, string next, bool expected)
        => Assert.Equal(expected, OrderStatuses.IsValidTransition(current, next));
}

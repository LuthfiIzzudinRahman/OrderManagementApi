using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OrderManagementApi.DTOs;
using OrderManagementApi.Services;

namespace OrderManagementApi.Middleware;

public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try { await next(context); }
        catch (Exception ex)
        {
            var (status, code, message) = ex switch
            {
                OrderException oe => (oe.StatusCode, oe.Code, oe.Message),
                DbUpdateConcurrencyException => (409, "CONCURRENCY_CONFLICT", "Data telah diubah oleh request lain."),
                OperationCanceledException when context.RequestAborted.IsCancellationRequested => (499, "REQUEST_CANCELLED", "Request dibatalkan."),
                _ => (500, "INTERNAL_SERVER_ERROR", "Terjadi kesalahan pada server.")
            };
            if (status >= 500) logger.LogError(ex, "Unhandled error for {Path}", context.Request.Path);
            else logger.LogWarning(ex, "Request failed with {Code}: {Message}", code, message);
            if (context.Response.HasStarted) throw;
            context.Response.Clear();
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new ApiError(code, message, context.TraceIdentifier)));
        }
    }
}

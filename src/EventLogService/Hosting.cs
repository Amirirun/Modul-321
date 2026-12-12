using System.Text.Json;
using EventLogService.Messaging;
using EventLogService.Persistence;
using Microsoft.EntityFrameworkCore;
namespace EventLogService;
public static class Hosting
{
    public static WebApplication BuildApp(string[] args, bool runWorkers = true)
    {
        var builder = WebApplication.CreateBuilder(args);
        var connection = Broker.Required(builder.Configuration, "ConnectionStrings:Database");
        Broker.Factory(builder.Configuration);
        builder.Services.AddDbContext<EventLogDbContext>(options => options.UseSqlite(connection));
        builder.Services.AddProblemDetails();
        builder.Services.AddScoped<EventStore>();
        if (runWorkers) builder.Services.AddHostedService<EventConsumer>();
        var app = builder.Build();
        app.UseCorrelation();
        app.UseExceptionHandler();
        using (var scope = app.Services.CreateScope()) scope.ServiceProvider.GetRequiredService<EventLogDbContext>().Database.EnsureCreated();
        app.MapGet("/health", async (EventLogDbContext db, CancellationToken ct) =>
        {
            try
            {
                await db.Events.Select(entry => entry.EventId).Take(1).ToListAsync(ct);
                return Results.Ok(new { status = "healthy", service = "EventLogService" });
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                app.Logger.LogWarning("Database health failed: {ErrorType}", error.GetType().Name);
                return Results.Json(new { status = "unhealthy" }, statusCode: 503);
            }
        });
        app.MapGet("/api/events", async (EventLogDbContext db, CancellationToken ct) =>
        {
            var payloads = await db.Events.AsNoTracking().OrderByDescending(entry => entry.OccurredAt).ThenBy(entry => entry.EventId)
                .Take(100).Select(entry => entry.PayloadJson).ToListAsync(ct);
            return Results.Ok(payloads.Select(payload => JsonSerializer.Deserialize<JsonElement>(payload)).ToArray());
        });
        return app;
    }
}

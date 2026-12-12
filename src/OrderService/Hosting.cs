using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using OrderService.Messaging;
using OrderService.Persistence;
namespace OrderService;
public static class Hosting
{
    public static WebApplication BuildApp(string[] args, bool runWorkers = true, Action<WebApplicationBuilder>? customize = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        var connection = Broker.Required(builder.Configuration, "ConnectionStrings:Database");
        builder.AddOrderSecurity();
        var menuAddress = Broker.Required(builder.Configuration, "MenuService:BaseUrl");
        if (!Uri.TryCreate(menuAddress, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new InvalidOperationException("MenuService:BaseUrl benötigt eine HTTP-Adresse.");
        Broker.Factory(builder.Configuration); // Validate required configuration before starting.
        builder.Services.AddDbContext<OrderDbContext>(options => options.UseSqlite(connection));
        builder.Services.AddHttpClient<MenuClient>(client => { client.BaseAddress = uri; client.Timeout = TimeSpan.FromSeconds(5); });
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow);
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton<IEventPublisher, RabbitPublisher>();
        builder.Services.AddScoped<OutboxDispatcher>();
        if (runWorkers) builder.Services.AddHostedService<OutboxWorker>();
        customize?.Invoke(builder);
        var app = builder.Build();
        app.UseCorrelation();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        using (var scope = app.Services.CreateScope()) scope.ServiceProvider.GetRequiredService<OrderDbContext>().Database.EnsureCreated();
        app.MapGet("/health", async (OrderDbContext db, CancellationToken ct) =>
        {
            try
            {
                await db.Orders.Select(order => order.Id).Take(1).ToListAsync(ct);
                await db.OutboxMessages.Select(message => message.EventId).Take(1).ToListAsync(ct);
                return Results.Ok(new { status = "healthy", service = "OrderService" });
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                app.Logger.LogWarning("Database health failed: {ErrorType}", error.GetType().Name);
                return Results.Json(new { status = "unhealthy" }, statusCode: 503);
            }
        });
        app.MapOrderEndpoints();
        return app;
    }
}

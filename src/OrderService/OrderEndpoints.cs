using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrderService.Persistence;
namespace OrderService;
public sealed record CreateOrderRequest(Guid MenuId);
public sealed record OrderResponse(Guid Id, Guid UserId, Guid MenuId, string MenuName, int PriceCents, string Status, DateTime CreatedAt, DateTime? ReadyAt);
public static class OrderEndpoints
{
    public static OrderResponse Response(Order order) => new(order.Id, order.UserId, order.MenuId, order.MenuName, order.PriceCents, order.Status.ToString(), order.CreatedAt, order.ReadyAt);
    public static OutboxMessage Event(Order order, string type, string correlationId, DateTime now) => new()
    {
        EventId = Guid.NewGuid(), OrderId = order.Id, Sequence = type == "OrderCreated" ? 1 : 2,
        CreatedAt = now, NextAttemptAt = now,
        PayloadJson = "" // Set below with the generated EventId.
    };
    public static void SetPayload(OutboxMessage message, Order order, string type, string correlationId) =>
        message.PayloadJson = JsonSerializer.Serialize(new
        {
            eventId = message.EventId, eventType = type, schemaVersion = 1, occurredAt = message.CreatedAt, correlationId,
            data = new { orderId = order.Id, userId = order.UserId, menuId = order.MenuId, menuName = order.MenuName, priceCents = order.PriceCents, status = order.Status.ToString() }
        });
    public static void MapOrderEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/orders").RequireAuthorization("Customer");
        api.MapPost("", async (CreateOrderRequest request, HttpContext context, OrderDbContext db, MenuClient menus, CancellationToken ct) =>
        {
            if (request.MenuId == Guid.Empty) return Results.Problem(statusCode: 400, title: "menuId muss eine gültige, nicht leere GUID sein.");
            var correlationId = (string)context.Items[Correlation.Header]!;
            var result = await menus.FindAsync(request.MenuId, correlationId, ct);
            if (result.Status != 200) return Results.Problem(statusCode: result.Status, title: result.Status == 404 ? "Menü nicht gefunden." : "MenuService nicht verfügbar.");
            var now = DateTime.UtcNow;
            var order = new Order { Id = Guid.NewGuid(), UserId = Guid.Parse(context.User.FindFirstValue("sub")!), MenuId = result.Menu!.Id, MenuName = result.Menu.Name, PriceCents = result.Menu.PriceCents, CreatedAt = now };
            var message = Event(order, "OrderCreated", correlationId, now);
            SetPayload(message, order, "OrderCreated", correlationId);
            db.Orders.Add(order); db.OutboxMessages.Add(message);
            await db.SaveChangesAsync(ct); // EF transaction: order and event are committed together.
            app.Logger.LogInformation("OrderCreated OrderId={OrderId} EventId={EventId} CorrelationId={CorrelationId}", order.Id, message.EventId, correlationId);
            return Results.Json(Response(order), statusCode: 201);
        });
        api.MapGet("/my", async (ClaimsPrincipal user, OrderDbContext db, CancellationToken ct) =>
        {
            var id = Guid.Parse(user.FindFirstValue("sub")!);
            var orders = await db.Orders.AsNoTracking().Where(order => order.UserId == id).OrderByDescending(order => order.CreatedAt).ToListAsync(ct);
            return Results.Ok(orders.Select(Response));
        });
        api.MapGet("", async (OrderDbContext db, CancellationToken ct) =>
            Results.Ok((await db.Orders.AsNoTracking().OrderByDescending(order => order.CreatedAt).ToListAsync(ct)).Select(Response))).RequireAuthorization("Admin");
        api.MapPatch("/{id}/ready", async (string id, HttpContext context, OrderDbContext db, CancellationToken ct) =>
        {
            if (!Guid.TryParse(id, out var orderId) || orderId == Guid.Empty) return Results.Problem(statusCode: 400, title: "Ungültige Bestell-ID.");
            var now = DateTime.UtcNow;
            // SQLite serialises writers; conditional update additionally protects the transition.
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var changed = await db.Orders.Where(order => order.Id == orderId && order.Status == OrderStatus.Created)
                .ExecuteUpdateAsync(update => update.SetProperty(order => order.Status, OrderStatus.Ready).SetProperty(order => order.ReadyAt, now), ct);
            var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(order => order.Id == orderId, ct);
            if (order is null) return Results.Problem(statusCode: 404, title: "Bestellung nicht gefunden.");
            if (changed == 1)
            {
                var correlationId = (string)context.Items[Correlation.Header]!;
                var message = Event(order, "OrderReady", correlationId, now);
                SetPayload(message, order, "OrderReady", correlationId);
                db.OutboxMessages.Add(message); await db.SaveChangesAsync(ct);
                app.Logger.LogInformation("OrderReady OrderId={OrderId} EventId={EventId} CorrelationId={CorrelationId}", order.Id, message.EventId, correlationId);
            }
            await transaction.CommitAsync(ct);
            return Results.Ok(Response(order));
        }).RequireAuthorization("Admin");
    }
}

using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
string Required(string key) => builder.Configuration[key] is { Length: > 0 } value
    ? value : throw new InvalidOperationException($"Missing configuration: {key}");
var secret = Required("Jwt:Key");
if (secret.Length < 32 || secret.Any(character => character > 127))
    throw new InvalidOperationException("Jwt:Key must contain at least 32 ASCII characters.");
var issuer = Required("Jwt:Issuer");
var audience = Required("Jwt:Audience");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = issuer, ValidAudience = audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(secret)),
        ValidateIssuerSigningKey = true, ValidateLifetime = true,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.FromSeconds(30), RoleClaimType = "role", NameClaimType = "name"
    };
});
builder.Services.AddAuthorization();
builder.Services.AddProblemDetails();
builder.Services.AddDbContext<MenuDatabase>(options =>
    options.UseSqlite(Required("ConnectionStrings:Database")));
var app = builder.Build();
app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    var id = context.Request.Headers["X-Correlation-ID"].ToString();
    if (id.Length is < 1 or > 64 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
        id = Guid.NewGuid().ToString("N");
    context.Response.Headers["X-Correlation-ID"] = id;
    await next();
    app.Logger.LogInformation("{Method} {Path} returned {StatusCode}; CorrelationId={CorrelationId}",
        context.Request.Method, context.Request.Path, context.Response.StatusCode, id);
});
app.UseAuthentication();
app.UseAuthorization();
await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<MenuDatabase>();
    await database.Database.EnsureCreatedAsync();
    if (!await database.Menus.AnyAsync())
    {
        database.Menus.Add(new Menu(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Pasta mit Tomatensauce", 1250));
        await database.SaveChangesAsync();
    }
}
app.MapGet("/health", async (MenuDatabase db) =>
    await db.Database.CanConnectAsync() ? Results.Ok() : Results.StatusCode(503));
app.MapGet("/api/menus", async (MenuDatabase db, CancellationToken ct) =>
    await db.Menus.AsNoTracking().OrderBy(menu => menu.Name).ThenBy(menu => menu.Id).ToListAsync(ct));
app.MapGet("/api/menus/{id}", async (Guid id, MenuDatabase db, CancellationToken ct) =>
    await db.Menus.FindAsync([id], ct) is { } menu ? Results.Ok(menu) : Results.NotFound());
app.MapPost("/api/menus", async (NewMenu input, MenuDatabase db, CancellationToken ct) =>
{
    var name = input.Name?.Trim();
    if (name is not { Length: >= 1 and <= 100 } || input.PriceCents is < 1 or > 100000)
        return Results.Problem(statusCode: 400, title: "Ungültiges Menü",
            detail: "Name: 1–100 Zeichen. Preis: 1–100000 Rappen.");
    var menu = new Menu(Guid.NewGuid(), name, input.PriceCents);
    db.Menus.Add(menu);
    await db.SaveChangesAsync(ct);
    return Results.Created($"/api/menus/{menu.Id}", menu);
}).RequireAuthorization(policy => policy.RequireRole("Admin"));
app.Run();

record NewMenu(string? Name, int PriceCents);
record Menu(Guid Id, string Name, int PriceCents);
class MenuDatabase(DbContextOptions<MenuDatabase> options) : DbContext(options)
{
    public DbSet<Menu> Menus => Set<Menu>();
}

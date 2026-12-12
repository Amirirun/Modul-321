using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
string Required(string key) => builder.Configuration[key] is { Length: > 0 } value
    ? value : throw new InvalidOperationException($"Missing configuration: {key}");
var secret = Required("Jwt:Key");
if (secret.Length < 32 || secret.Any(character => character > 127))
    throw new InvalidOperationException("Jwt:Key must contain at least 32 ASCII characters.");
var issuer = Required("Jwt:Issuer");
var audience = Required("Jwt:Audience");
var key = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(secret));
var accounts = new Dictionary<string, (string Id, string Role, byte[] Digest)>(StringComparer.Ordinal)
{
    ["admin"] = ("00000000-0000-4000-8000-000000000001", "Admin", Digest(Required("DemoUsers:AdminPassword"))),
    ["user1"] = ("00000000-0000-4000-8000-000000000002", "User", Digest(Required("DemoUsers:User1Password"))),
    ["user2"] = ("00000000-0000-4000-8000-000000000003", "User", Digest(Required("DemoUsers:User2Password")))
};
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
app.MapGet("/health", () => Results.Ok());
app.MapPost("/api/auth/login", (Login request, HttpContext context) =>
{
    if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrEmpty(request.Password))
        return Results.BadRequest();
    if (!accounts.TryGetValue(request.Username, out var account) ||
        !CryptographicOperations.FixedTimeEquals(account.Digest, Digest(request.Password)))
        return Results.Unauthorized();

    var now = DateTime.UtcNow;
    var expiresAt = now.AddHours(1);
    var jwt = new JwtSecurityToken(issuer, audience,
        [new Claim("sub", account.Id), new Claim("name", request.Username), new Claim("role", account.Role)],
        now, expiresAt, new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(new { accessToken = new JwtSecurityTokenHandler().WriteToken(jwt), expiresAt,
        username = request.Username, role = account.Role });
});
app.Run();

static byte[] Digest(string password) => SHA256.HashData(Encoding.UTF8.GetBytes(password));
record Login(string? Username, string? Password);

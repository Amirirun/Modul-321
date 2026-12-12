using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using OrderService.Messaging;
namespace OrderService;
public static class Security
{
    public static void AddOrderSecurity(this WebApplicationBuilder builder)
    {
        var issuer = Broker.Required(builder.Configuration, "Jwt:Issuer");
        var audience = Broker.Required(builder.Configuration, "Jwt:Audience");
        var key = Broker.Required(builder.Configuration, "Jwt:Key");
        if (key.Length < 32 || key.Any(ch => ch > 127))
            throw new InvalidOperationException("Jwt:Key benötigt mindestens 32 ASCII-Zeichen.");
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(key)),
                ValidateIssuer = true, ValidIssuer = issuer, ValidateAudience = true, ValidAudience = audience,
                ValidateLifetime = true, RequireExpirationTime = true, RequireSignedTokens = true,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256], ClockSkew = TimeSpan.FromSeconds(30),
                RoleClaimType = "role", NameClaimType = "name"
            };
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    var subjects = context.Principal!.FindAll("sub").ToArray();
                    if (subjects.Length != 1 || !Guid.TryParse(subjects[0].Value, out var id) || id == Guid.Empty)
                        context.Fail("Ungültige Benutzeridentität.");
                    return Task.CompletedTask;
                }
            };
        });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("Customer", policy => policy.RequireAuthenticatedUser().RequireRole("User", "Admin"));
            options.AddPolicy("Admin", policy => policy.RequireAuthenticatedUser().RequireRole("Admin"));
        });
    }
}

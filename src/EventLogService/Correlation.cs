using System.Text.RegularExpressions;
namespace EventLogService;
public static partial class Correlation
{
    public const string Header = "X-Correlation-ID";
    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidId();
    public static bool IsValid(string? value) => value is not null && ValidId().IsMatch(value);
    public static void UseCorrelation(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var supplied = context.Request.Headers[Header].ToString();
            var id = IsValid(supplied) ? supplied : Guid.NewGuid().ToString("N");
            context.Items[Header] = id;
            context.Response.Headers[Header] = id;
            using var scope = app.Logger.BeginScope(new Dictionary<string, object?> { ["Service"] = app.Environment.ApplicationName, ["CorrelationId"] = id });
            await next(context);
            app.Logger.LogInformation("HTTP {Method} {Path} {Status} CorrelationId={CorrelationId}", context.Request.Method, context.Request.Path, context.Response.StatusCode, id);
        });
    }
}

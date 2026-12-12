using System.Net;
namespace OrderService;
public sealed record MenuDto(Guid Id, string Name, int PriceCents);
public sealed record MenuResult(MenuDto? Menu, int Status);
public sealed class MenuClient(HttpClient http)
{
    public async Task<MenuResult> FindAsync(Guid id, string correlationId, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/menus/" + id);
            request.Headers.Add(Correlation.Header, correlationId);
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return new(null, 404);
            if (!response.IsSuccessStatusCode) return new(null, 503);
            var menu = await response.Content.ReadFromJsonAsync<MenuDto>(ct);
            if (menu is null || menu.Id != id || string.IsNullOrWhiteSpace(menu.Name) || menu.Name.Trim().Length > 100 || menu.PriceCents is < 1 or > 100000)
                return new(null, 503);
            return new(menu with { Name = menu.Name.Trim() }, 200);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(null, 503); }
        catch (HttpRequestException) { return new(null, 503); }
        catch (System.Text.Json.JsonException) { return new(null, 503); }
        catch (NotSupportedException) { return new(null, 503); }
    }
}

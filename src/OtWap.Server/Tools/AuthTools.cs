using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace OtWap.Server.Tools;

[McpServerToolType]
public class AuthTools
{
    private readonly HttpClient _http;

    public AuthTools(IHttpClientFactory httpClientFactory)
    {
        _http = httpClientFactory.CreateClient("BridgeClient");
    }

    [McpServerTool, Description(
        "Get the WhatsApp authentication QR code for linking this instance. " +
        "Returns a base64-encoded PNG QR code image that must be scanned with " +
        "the WhatsApp mobile app. Returns status 'connected' if already authenticated.")]
    public async Task<string> GetWhatsAppQrCode(CancellationToken cancellationToken = default)
    {
        var response = await _http.GetAsync("api/auth/qr", cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    [McpServerTool, Description(
        "Check the WhatsApp connection status. " +
        "Returns whether the instance is connected, disconnected, or connecting.")]
    public async Task<string> GetWhatsAppStatus(CancellationToken cancellationToken = default)
    {
        var response = await _http.GetAsync("api/auth/status", cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    [McpServerTool, Description(
        "Log out the current WhatsApp session. " +
        "This will require re-scanning the QR code to reconnect.")]
    public async Task<string> WhatsAppLogout(CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync("api/auth/logout", null, cancellationToken);
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Serialize(new { success = true, message = "Logged out. Scan QR code to reconnect." });
    }
}

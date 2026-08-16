using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OtWap.Server.Configuration;
using OtWap.Server.WhatsApp.Models;

namespace OtWap.Server.WhatsApp;

public class WhatsAppClient : IWhatsAppClient
{
    private readonly HttpClient _http;

    public WhatsAppClient(HttpClient http, IOptions<WhatsAppOptions> options)
    {
        _http = http;
    }

    public async Task<SendMessageResponse> SendTextMessageAsync(
        string recipientPhoneNumber,
        string text,
        CancellationToken cancellationToken = default)
    {
        var payload = new { to = recipientPhoneNumber, text };

        var response = await _http.PostAsJsonAsync(
            "api/messages/send-text", payload, cancellationToken);
        await EnsureBridgeSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<SendMessageResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Empty response from bridge");
    }

    public async Task<SendMessageResponse> SendMediaMessageAsync(
        string recipientPhoneNumber,
        string mediaType,
        string mediaUrl,
        string? caption = null,
        string? filename = null,
        CancellationToken cancellationToken = default)
    {
        var payload = new { to = recipientPhoneNumber, mediaType, mediaUrl, caption, filename };

        var response = await _http.PostAsJsonAsync(
            "api/messages/send-media", payload, cancellationToken);
        await EnsureBridgeSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<SendMessageResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Empty response from bridge");
    }

    public async Task<SendMessageResponse> SendMediaByIdAsync(
        string recipientPhoneNumber,
        string mediaType,
        string mediaId,
        string? caption = null,
        string? filename = null,
        CancellationToken cancellationToken = default)
    {
        var payload = new { to = recipientPhoneNumber, mediaType, mediaId, caption, filename };

        var response = await _http.PostAsJsonAsync(
            "api/messages/send-media-by-id", payload, cancellationToken);
        await EnsureBridgeSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<SendMessageResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Empty response from bridge");
    }

    public async Task<MediaUploadResponse> UploadMediaAsync(
        byte[] fileBytes,
        string mimeType,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
        content.Add(fileContent, "file", fileName);
        content.Add(new StringContent(mimeType), "mimeType");
        content.Add(new StringContent(fileName), "fileName");

        var response = await _http.PostAsync("api/media/upload", content, cancellationToken);
        await EnsureBridgeSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<MediaUploadResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Empty response from bridge");
    }

    public async Task<(byte[] Data, string MimeType, string FileName)> DownloadMediaAsync(
        string mediaId,
        CancellationToken cancellationToken = default)
    {
        // Escape before interpolating: an unescaped id containing %2f (or ../) is decoded by the
        // sidecar's router into path separators and walks out of the media cache directory.
        var response = await _http.GetAsync(
            $"api/media/{Uri.EscapeDataString(mediaId)}/download", cancellationToken);
        await EnsureBridgeSuccessAsync(response, cancellationToken);

        var data = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var mime = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        var fileName = response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                       ?? $"media_{mediaId}";

        return (data, mime, fileName);
    }

    public async Task<SendMessageResponse> SendGroupTextMessageAsync(
        string groupId,
        string text,
        CancellationToken cancellationToken = default)
    {
        var payload = new { groupId, text };

        var response = await _http.PostAsJsonAsync(
            "api/messages/send-group-text", payload, cancellationToken);
        await EnsureBridgeSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<SendMessageResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Empty response from bridge");
    }

    public async Task<IReadOnlyList<GroupInfo>> ListGroupsAsync(
        CancellationToken cancellationToken = default)
    {
        var response = await _http.GetAsync("api/groups", cancellationToken);
        await EnsureBridgeSuccessAsync(response, cancellationToken);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("data", out var data))
        {
            return data.Deserialize<List<GroupInfo>>() ?? [];
        }

        return [];
    }

    /// <summary>
    /// Throws with the bridge's own error text attached.
    /// <para>
    /// <c>EnsureSuccessStatusCode()</c> discards the response body, so a real explanation from the
    /// sidecar ("WhatsApp not connected", "Media not found in cache") reached the MCP client as the
    /// generic "An error occurred invoking 'X'." and left the caller with nothing to act on.
    /// </para>
    /// </summary>
    private static async Task EnsureBridgeSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var detail = TryReadErrorField(body) ?? Truncate(body, 500);

        throw new HttpRequestException(
            $"WhatsApp bridge returned {(int)response.StatusCode} {response.ReasonPhrase}" +
            (string.IsNullOrWhiteSpace(detail) ? "." : $": {detail}"),
            null,
            response.StatusCode);
    }

    private static string? TryReadErrorField(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("error", out var error))
            {
                return error.GetString();
            }
        }
        catch (JsonException)
        {
            // Not JSON — fall back to the raw body.
        }

        return null;
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}

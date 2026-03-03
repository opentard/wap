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
        response.EnsureSuccessStatusCode();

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
        response.EnsureSuccessStatusCode();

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
        response.EnsureSuccessStatusCode();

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
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<MediaUploadResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Empty response from bridge");
    }

    public async Task<(byte[] Data, string MimeType, string FileName)> DownloadMediaAsync(
        string mediaId,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.GetAsync($"api/media/{mediaId}/download", cancellationToken);
        response.EnsureSuccessStatusCode();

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
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<SendMessageResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Empty response from bridge");
    }

    public async Task<IReadOnlyList<GroupInfo>> ListGroupsAsync(
        CancellationToken cancellationToken = default)
    {
        var response = await _http.GetFromJsonAsync<JsonElement>(
            "api/groups", cancellationToken: cancellationToken);

        if (response.TryGetProperty("data", out var data))
        {
            return data.Deserialize<List<GroupInfo>>() ?? [];
        }

        return [];
    }
}

using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using OtWap.Server.MessageStore;
using OtWap.Server.WhatsApp;

namespace OtWap.Server.Tools;

[McpServerToolType]
public class FileTools
{
    private readonly IWhatsAppClient _client;
    private readonly IMessageStore _store;

    public FileTools(IWhatsAppClient client, IMessageStore store)
    {
        _client = client;
        _store = store;
    }

    [McpServerTool, Description(
        "Send a file (image, document, audio, or video) to a WhatsApp user via URL. " +
        "The URL must be publicly accessible.")]
    public async Task<string> SendFile(
        [Description("Recipient phone number in E.164 format")]
        string recipientPhoneNumber,
        [Description("Type of media: 'image', 'document', 'audio', or 'video'")]
        string mediaType,
        [Description("Publicly accessible URL of the file to send")]
        string fileUrl,
        [Description("Optional caption for the media (not supported for audio)")]
        string? caption = null,
        [Description("Filename with extension, required for documents (e.g. 'report.pdf')")]
        string? filename = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _client.SendMediaMessageAsync(
            recipientPhoneNumber, mediaType, fileUrl, caption, filename, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            success = true,
            messageId = result.MessageId
        });
    }

    [McpServerTool, Description(
        "Upload a file from base64-encoded content and send it to a WhatsApp user. " +
        "Use this when you have the file content directly rather than a URL.")]
    public async Task<string> UploadAndSendFile(
        [Description("Recipient phone number in E.164 format")]
        string recipientPhoneNumber,
        [Description("Base64-encoded file content")]
        string base64Content,
        [Description("MIME type of the file, e.g. 'application/pdf', 'image/png'")]
        string mimeType,
        [Description("Filename with extension, e.g. 'report.pdf'")]
        string fileName,
        CancellationToken cancellationToken = default)
    {
        var bytes = Convert.FromBase64String(base64Content);
        var upload = await _client.UploadMediaAsync(bytes, mimeType, fileName, cancellationToken);

        var mediaType = MimeTypeToMediaType(mimeType);
        var result = await _client.SendMediaByIdAsync(
            recipientPhoneNumber, mediaType, upload.MediaId,
            filename: fileName, cancellationToken: cancellationToken);

        return JsonSerializer.Serialize(new
        {
            success = true,
            mediaId = upload.MediaId,
            messageId = result.MessageId
        });
    }

    [McpServerTool, Description(
        "Download a file received in a WhatsApp message. " +
        "Returns the file content as base64-encoded string with its MIME type.")]
    public async Task<string> DownloadReceivedFile(
        [Description("The WhatsApp media ID from a received message")]
        string mediaId,
        CancellationToken cancellationToken = default)
    {
        var (data, mimeType, fileName) = await _client.DownloadMediaAsync(mediaId, cancellationToken);
        var base64 = Convert.ToBase64String(data);
        return JsonSerializer.Serialize(new
        {
            fileName,
            mimeType,
            sizeBytes = data.Length,
            base64Content = base64
        });
    }

    [McpServerTool, Description(
        "List received messages that contain files (images, documents, audio, video). " +
        "Returns message metadata including media IDs that can be used with DownloadReceivedFile.")]
    public string ListReceivedFiles(
        [Description("Optional phone number filter in E.164 format")]
        string? fromPhoneNumber = null,
        [Description("Optional ISO 8601 timestamp to only return messages after this time")]
        string? since = null)
    {
        var sinceDate = since is not null ? DateTimeOffset.Parse(since) : (DateTimeOffset?)null;
        var messages = _store.GetMessages(fromPhoneNumber, sinceDate)
            .Where(m => m.MediaId is not null)
            .ToList();
        return JsonSerializer.Serialize(new { count = messages.Count, messages });
    }

    private static string MimeTypeToMediaType(string mimeType)
    {
        if (mimeType.StartsWith("image/")) return "image";
        if (mimeType.StartsWith("audio/")) return "audio";
        if (mimeType.StartsWith("video/")) return "video";
        return "document";
    }
}

using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using OtWap.Server.MessageStore;
using OtWap.Server.WhatsApp;

namespace OtWap.Server.Tools;

[McpServerToolType]
public class MessagingTools
{
    private readonly IWhatsAppClient _client;
    private readonly IMessageStore _store;

    public MessagingTools(IWhatsAppClient client, IMessageStore store)
    {
        _client = client;
        _store = store;
    }

    [McpServerTool, Description(
        "Send a text message to a WhatsApp user.")]
    public async Task<string> SendTextMessage(
        [Description("Recipient phone number in E.164 format, e.g. +14155552671")]
        string recipientPhoneNumber,
        [Description("The text content of the message to send")]
        string message,
        CancellationToken cancellationToken = default)
    {
        var result = await _client.SendTextMessageAsync(recipientPhoneNumber, message, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            success = true,
            messageId = result.MessageId
        });
    }

    [McpServerTool, Description(
        "Retrieve recent messages received from a specific WhatsApp user. " +
        "Returns messages stored since the webhook started receiving them.")]
    public string ReceiveMessages(
        [Description("Phone number to filter messages from, in E.164 format")]
        string fromPhoneNumber,
        [Description("Optional ISO 8601 timestamp to only return messages after this time")]
        string? since = null)
    {
        var sinceDate = since is not null ? DateTimeOffset.Parse(since) : (DateTimeOffset?)null;
        var messages = _store.GetMessages(fromPhoneNumber, sinceDate);
        return JsonSerializer.Serialize(new { count = messages.Count, messages });
    }

    [McpServerTool, Description(
        "Retrieve all recent incoming messages from all users. " +
        "Useful for checking what new messages have arrived.")]
    public string ReceiveAllMessages(
        [Description("Optional ISO 8601 timestamp to only return messages after this time")]
        string? since = null)
    {
        var sinceDate = since is not null ? DateTimeOffset.Parse(since) : (DateTimeOffset?)null;
        var messages = _store.GetMessages(since: sinceDate);
        return JsonSerializer.Serialize(new { count = messages.Count, messages });
    }
}

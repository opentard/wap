using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using OtWap.Server.MessageStore;
using OtWap.Server.WhatsApp;

namespace OtWap.Server.Tools;

[McpServerToolType]
public class ChannelTools
{
    private readonly IWhatsAppClient _client;
    private readonly IMessageStore _store;

    public ChannelTools(IWhatsAppClient client, IMessageStore store)
    {
        _client = client;
        _store = store;
    }

    [McpServerTool, Description(
        "List all WhatsApp groups the connected account is a member of.")]
    public async Task<string> ListGroups(CancellationToken cancellationToken = default)
    {
        var groups = await _client.ListGroupsAsync(cancellationToken);
        return JsonSerializer.Serialize(new { count = groups.Count, groups });
    }

    [McpServerTool, Description(
        "Send a text message to a WhatsApp group by its group ID.")]
    public async Task<string> SendGroupMessage(
        [Description("The WhatsApp group ID to send the message to")]
        string groupId,
        [Description("The text content of the message to send")]
        string message,
        CancellationToken cancellationToken = default)
    {
        var result = await _client.SendGroupTextMessageAsync(groupId, message, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            success = true,
            messageId = result.MessageId
        });
    }

    [McpServerTool, Description(
        "Retrieve recent messages from a specific WhatsApp group.")]
    public string ReceiveGroupMessages(
        [Description("The WhatsApp group ID to retrieve messages from")]
        string groupId,
        [Description("Optional ISO 8601 timestamp to only return messages after this time")]
        string? since = null)
    {
        var sinceDate = since is not null ? DateTimeOffset.Parse(since) : (DateTimeOffset?)null;
        var messages = _store.GetGroupMessages(groupId, sinceDate);
        return JsonSerializer.Serialize(new { count = messages.Count, messages });
    }

    [McpServerTool, Description(
        "Start a direct message conversation with a WhatsApp user. " +
        "Sends an initial message to open the DM channel.")]
    public async Task<string> JoinDirectMessageChannel(
        [Description("Phone number of the user in E.164 format")]
        string phoneNumber,
        [Description("Initial message to send to open the conversation")]
        string initialMessage,
        CancellationToken cancellationToken = default)
    {
        var result = await _client.SendTextMessageAsync(phoneNumber, initialMessage, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            success = true,
            channel = "direct",
            phoneNumber,
            messageId = result.MessageId
        });
    }
}

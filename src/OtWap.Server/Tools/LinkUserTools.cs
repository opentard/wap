using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;
using OtWap.Server.MessageStore;

namespace OtWap.Server.Tools;

[McpServerToolType]
public partial class LinkUserTools
{
    private readonly IMessageStore _store;

    public LinkUserTools(IMessageStore store)
    {
        _store = store;
    }

    [McpServerTool, Description(
        "Link a WhatsApp user by their phone number. " +
        "Validates the phone number format (E.164) and checks if any messages " +
        "have been received from this number. Returns the user's display name if known.")]
    public string LinkWhatsAppUser(
        [Description("Phone number in E.164 format, e.g. +14155552671")]
        string phoneNumber)
    {
        if (!E164Regex().IsMatch(phoneNumber))
        {
            return JsonSerializer.Serialize(new
            {
                success = false,
                error = "Invalid phone number format. Must be E.164 format (e.g. +14155552671)."
            });
        }

        var messages = _store.GetMessages(fromPhoneNumber: phoneNumber);

        if (messages.Count > 0)
        {
            var latestName = messages[^1].SenderName;
            return JsonSerializer.Serialize(new
            {
                success = true,
                phoneNumber,
                displayName = latestName,
                messageCount = messages.Count,
                status = "linked"
            });
        }

        return JsonSerializer.Serialize(new
        {
            success = true,
            phoneNumber,
            displayName = (string?)null,
            messageCount = 0,
            status = "linked_no_history"
        });
    }

    [GeneratedRegex(@"^\+[1-9]\d{1,14}$")]
    private static partial Regex E164Regex();
}

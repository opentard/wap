using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OtWap.Server.Configuration;
using OtWap.Server.MessageStore;
using OtWap.Server.WhatsApp.Models;

namespace OtWap.Server.Webhooks;

[ApiController]
[Route("webhooks/whatsapp")]
public class WebhookController : ControllerBase
{
    /// <summary>Header the bridge sidecar uses to prove a webhook really came from it.</summary>
    public const string TokenHeader = "X-Webhook-Token";

    private readonly IMessageStore _store;
    private readonly WhatsAppOptions _options;
    private readonly ILogger<WebhookController> _logger;

    public WebhookController(
        IMessageStore store,
        IOptions<WhatsAppOptions> options,
        ILogger<WebhookController> logger)
    {
        _store = store;
        _options = options.Value;
        _logger = logger;
    }

    [HttpPost]
    public IActionResult ReceiveNotification([FromBody] BridgeWebhookPayload payload)
    {
        // Anything stored here is fed to the agent as a genuine inbound WhatsApp message, so an
        // unauthenticated writer can put words in a trusted contact's mouth. When a verify token
        // is configured, demand it.
        if (!IsAuthorized())
        {
            _logger.LogWarning("Rejected webhook with missing or invalid {Header}", TokenHeader);
            return Unauthorized();
        }

        if (payload.Messages is null)
            return Ok();

        foreach (var msg in payload.Messages)
        {
            // A JSON `null` inside the array deserializes to a null element, and the body is
            // attacker-supplied whenever no verify token is configured.
            if (msg is null || string.IsNullOrWhiteSpace(msg.Id) || string.IsNullOrWhiteSpace(msg.From))
            {
                _logger.LogWarning("Skipping malformed webhook message with no id or sender");
                continue;
            }

            _store.AddMessage(new StoredMessage
            {
                MessageId = msg.Id,
                FromPhoneNumber = msg.From,
                SenderName = msg.SenderName ?? "Unknown",
                MessageType = string.IsNullOrWhiteSpace(msg.Type) ? "text" : msg.Type,
                TextBody = msg.Text?.Body,
                MediaId = msg.Image?.Id ?? msg.Document?.Id
                          ?? msg.Audio?.Id ?? msg.Video?.Id,
                MediaMimeType = msg.Image?.MimeType ?? msg.Document?.MimeType
                                ?? msg.Audio?.MimeType ?? msg.Video?.MimeType,
                MediaCaption = msg.Image?.Caption ?? msg.Document?.Caption,
                GroupId = msg.GroupId,
                ReceivedAt = DateTimeOffset.UtcNow
            });

            _logger.LogInformation("Stored message {MessageId} from {From}", msg.Id, msg.From);
        }

        return Ok();
    }

    private bool IsAuthorized()
    {
        var expected = _options.WebhookVerifyToken;
        if (string.IsNullOrEmpty(expected))
            return true; // No token configured — accept, and warn about it at startup.

        if (!Request.Headers.TryGetValue(TokenHeader, out var provided))
            return false;

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided.ToString()),
            Encoding.UTF8.GetBytes(expected));
    }
}

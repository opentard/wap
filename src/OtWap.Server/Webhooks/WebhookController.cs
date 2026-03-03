using Microsoft.AspNetCore.Mvc;
using OtWap.Server.MessageStore;
using OtWap.Server.WhatsApp.Models;

namespace OtWap.Server.Webhooks;

[ApiController]
[Route("webhooks/whatsapp")]
public class WebhookController : ControllerBase
{
    private readonly IMessageStore _store;
    private readonly ILogger<WebhookController> _logger;

    public WebhookController(
        IMessageStore store,
        ILogger<WebhookController> logger)
    {
        _store = store;
        _logger = logger;
    }

    [HttpPost]
    public IActionResult ReceiveNotification([FromBody] BridgeWebhookPayload payload)
    {
        if (payload.Messages is null)
            return Ok();

        foreach (var msg in payload.Messages)
        {
            var stored = new StoredMessage
            {
                MessageId = msg.Id,
                FromPhoneNumber = msg.From,
                SenderName = msg.SenderName ?? "Unknown",
                MessageType = msg.Type,
                TextBody = msg.Text?.Body,
                MediaId = msg.Image?.Id ?? msg.Document?.Id
                          ?? msg.Audio?.Id ?? msg.Video?.Id,
                MediaMimeType = msg.Image?.MimeType ?? msg.Document?.MimeType
                                ?? msg.Audio?.MimeType ?? msg.Video?.MimeType,
                MediaCaption = msg.Image?.Caption ?? msg.Document?.Caption,
                GroupId = msg.GroupId,
                ReceivedAt = DateTimeOffset.UtcNow
            };

            _store.AddMessage(stored);
            _logger.LogInformation("Stored message {MessageId} from {From}",
                stored.MessageId, stored.FromPhoneNumber);
        }

        return Ok();
    }
}

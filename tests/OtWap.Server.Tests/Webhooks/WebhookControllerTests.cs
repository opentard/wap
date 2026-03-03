using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using OtWap.Server.MessageStore;
using OtWap.Server.Webhooks;
using OtWap.Server.WhatsApp.Models;

namespace OtWap.Server.Tests.Webhooks;

public class WebhookControllerTests
{
    private static WebhookController CreateController(Mock<IMessageStore>? store = null)
    {
        store ??= new Mock<IMessageStore>();
        var logger = new Mock<ILogger<WebhookController>>();
        return new WebhookController(store.Object, logger.Object);
    }

    [Fact]
    public void ReceiveNotification_TextMessage_StoresCorrectly()
    {
        var store = new Mock<IMessageStore>();
        StoredMessage? captured = null;
        store.Setup(s => s.AddMessage(It.IsAny<StoredMessage>()))
            .Callback<StoredMessage>(m => captured = m);

        var controller = CreateController(store);
        var payload = MakeTextPayload("wamid.123", "+14155552671", "Alice", "Hello there");

        var result = controller.ReceiveNotification(payload);

        Assert.IsType<OkResult>(result);
        Assert.NotNull(captured);
        Assert.Equal("wamid.123", captured.MessageId);
        Assert.Equal("+14155552671", captured.FromPhoneNumber);
        Assert.Equal("Alice", captured.SenderName);
        Assert.Equal("text", captured.MessageType);
        Assert.Equal("Hello there", captured.TextBody);
        Assert.Null(captured.MediaId);
        Assert.Null(captured.GroupId);
    }

    [Fact]
    public void ReceiveNotification_ImageMessage_StoresMediaId()
    {
        var store = new Mock<IMessageStore>();
        StoredMessage? captured = null;
        store.Setup(s => s.AddMessage(It.IsAny<StoredMessage>()))
            .Callback<StoredMessage>(m => captured = m);

        var controller = CreateController(store);
        var payload = MakeMediaPayload("wamid.456", "+1234", "Bob", "image",
            "media-id-img", "image/jpeg", "Photo caption");

        controller.ReceiveNotification(payload);

        Assert.NotNull(captured);
        Assert.Equal("image", captured.MessageType);
        Assert.Equal("media-id-img", captured.MediaId);
        Assert.Equal("image/jpeg", captured.MediaMimeType);
        Assert.Equal("Photo caption", captured.MediaCaption);
    }

    [Fact]
    public void ReceiveNotification_DocumentMessage_StoresMediaId()
    {
        var store = new Mock<IMessageStore>();
        StoredMessage? captured = null;
        store.Setup(s => s.AddMessage(It.IsAny<StoredMessage>()))
            .Callback<StoredMessage>(m => captured = m);

        var controller = CreateController(store);
        var payload = MakeMediaPayload("wamid.789", "+5678", "Carol", "document",
            "media-id-doc", "application/pdf", null);

        controller.ReceiveNotification(payload);

        Assert.NotNull(captured);
        Assert.Equal("document", captured.MessageType);
        Assert.Equal("media-id-doc", captured.MediaId);
        Assert.Equal("application/pdf", captured.MediaMimeType);
    }

    [Fact]
    public void ReceiveNotification_GroupMessage_StoresGroupId()
    {
        var store = new Mock<IMessageStore>();
        StoredMessage? captured = null;
        store.Setup(s => s.AddMessage(It.IsAny<StoredMessage>()))
            .Callback<StoredMessage>(m => captured = m);

        var controller = CreateController(store);
        var payload = new BridgeWebhookPayload
        {
            Messages = [new WebhookMessage
            {
                Id = "wamid.grp", From = "+3333", SenderName = "Dan",
                Type = "text", Text = new WebhookTextBody { Body = "Group msg" },
                GroupId = "group-abc"
            }]
        };

        controller.ReceiveNotification(payload);

        Assert.NotNull(captured);
        Assert.Equal("group-abc", captured.GroupId);
        Assert.Equal("Dan", captured.SenderName);
    }

    [Fact]
    public void ReceiveNotification_MultipleMessages_StoresAll()
    {
        var store = new Mock<IMessageStore>();
        var captured = new List<StoredMessage>();
        store.Setup(s => s.AddMessage(It.IsAny<StoredMessage>()))
            .Callback<StoredMessage>(m => captured.Add(m));

        var controller = CreateController(store);
        var payload = new BridgeWebhookPayload
        {
            Messages = [
                new WebhookMessage { Id = "m1", From = "+1111", SenderName = "A", Type = "text", Text = new WebhookTextBody { Body = "Msg 1" } },
                new WebhookMessage { Id = "m2", From = "+2222", SenderName = "B", Type = "text", Text = new WebhookTextBody { Body = "Msg 2" } }
            ]
        };

        controller.ReceiveNotification(payload);

        Assert.Equal(2, captured.Count);
        Assert.Equal("A", captured[0].SenderName);
        Assert.Equal("B", captured[1].SenderName);
    }

    [Fact]
    public void ReceiveNotification_NullMessages_ReturnsOk()
    {
        var store = new Mock<IMessageStore>();
        var controller = CreateController(store);

        var result = controller.ReceiveNotification(new BridgeWebhookPayload());
        Assert.IsType<OkResult>(result);
        store.Verify(s => s.AddMessage(It.IsAny<StoredMessage>()), Times.Never);
    }

    [Fact]
    public void ReceiveNotification_MissingSenderName_DefaultsToUnknown()
    {
        var store = new Mock<IMessageStore>();
        StoredMessage? captured = null;
        store.Setup(s => s.AddMessage(It.IsAny<StoredMessage>()))
            .Callback<StoredMessage>(m => captured = m);

        var controller = CreateController(store);
        var payload = new BridgeWebhookPayload
        {
            Messages = [new WebhookMessage
            {
                Id = "wamid.nosender", From = "+9999", SenderName = null,
                Type = "text", Text = new WebhookTextBody { Body = "Hi" }
            }]
        };

        controller.ReceiveNotification(payload);

        Assert.NotNull(captured);
        Assert.Equal("Unknown", captured.SenderName);
    }

    // --- Helper Methods ---

    private static BridgeWebhookPayload MakeTextPayload(string msgId, string from, string name, string body)
    {
        return new BridgeWebhookPayload
        {
            Messages = [new WebhookMessage
            {
                Id = msgId, From = from, SenderName = name,
                Type = "text", Text = new WebhookTextBody { Body = body }
            }]
        };
    }

    private static BridgeWebhookPayload MakeMediaPayload(
        string msgId, string from, string name, string mediaType,
        string mediaId, string mimeType, string? caption)
    {
        var media = new WebhookMedia { Id = mediaId, MimeType = mimeType, Caption = caption };

        return new BridgeWebhookPayload
        {
            Messages = [new WebhookMessage
            {
                Id = msgId, From = from, SenderName = name, Type = mediaType,
                Image = mediaType == "image" ? media : null,
                Document = mediaType == "document" ? media : null,
                Audio = mediaType == "audio" ? media : null,
                Video = mediaType == "video" ? media : null
            }]
        };
    }
}

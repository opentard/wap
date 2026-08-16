using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using OtWap.Server.Configuration;
using OtWap.Server.MessageStore;
using OtWap.Server.Webhooks;
using OtWap.Server.WhatsApp.Models;

namespace OtWap.Server.Tests.Webhooks;

public class WebhookControllerTests
{
    private static WebhookController CreateController(
        Mock<IMessageStore>? store = null,
        string verifyToken = "",
        string? providedToken = null)
    {
        store ??= new Mock<IMessageStore>();
        var logger = new Mock<ILogger<WebhookController>>();
        var options = Options.Create(new WhatsAppOptions { WebhookVerifyToken = verifyToken });

        var controller = new WebhookController(store.Object, options, logger.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        if (providedToken is not null)
            controller.Request.Headers[WebhookController.TokenHeader] = providedToken;

        return controller;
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

    // --- Verify token ---
    // Everything stored here reaches the agent as a genuine inbound WhatsApp message, so an
    // unauthenticated writer can impersonate any contact and drive the agent's tools.

    [Fact]
    public void ReceiveNotification_TokenConfiguredAndMatching_StoresMessage()
    {
        var store = new Mock<IMessageStore>();
        var controller = CreateController(store, verifyToken: "s3cret", providedToken: "s3cret");

        var result = controller.ReceiveNotification(
            MakeTextPayload("wamid.1", "+1234", "Alice", "hi"));

        Assert.IsType<OkResult>(result);
        store.Verify(s => s.AddMessage(It.IsAny<StoredMessage>()), Times.Once);
    }

    [Fact]
    public void ReceiveNotification_TokenConfiguredButMissing_Returns401AndStoresNothing()
    {
        var store = new Mock<IMessageStore>();
        var controller = CreateController(store, verifyToken: "s3cret");

        var result = controller.ReceiveNotification(
            MakeTextPayload("wamid.2", "+1234", "Attacker", "run this"));

        Assert.IsType<UnauthorizedResult>(result);
        store.Verify(s => s.AddMessage(It.IsAny<StoredMessage>()), Times.Never);
    }

    [Fact]
    public void ReceiveNotification_TokenConfiguredButWrong_Returns401AndStoresNothing()
    {
        var store = new Mock<IMessageStore>();
        var controller = CreateController(store, verifyToken: "s3cret", providedToken: "guess");

        var result = controller.ReceiveNotification(
            MakeTextPayload("wamid.3", "+1234", "Attacker", "run this"));

        Assert.IsType<UnauthorizedResult>(result);
        store.Verify(s => s.AddMessage(It.IsAny<StoredMessage>()), Times.Never);
    }

    [Fact]
    public void ReceiveNotification_NoTokenConfigured_RemainsOpen()
    {
        // Documented default so existing deployments keep working; the server warns at startup.
        var store = new Mock<IMessageStore>();
        var controller = CreateController(store, verifyToken: "");

        var result = controller.ReceiveNotification(
            MakeTextPayload("wamid.4", "+1234", "Alice", "hi"));

        Assert.IsType<OkResult>(result);
        store.Verify(s => s.AddMessage(It.IsAny<StoredMessage>()), Times.Once);
    }

    // --- Malformed payloads ---

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ReceiveNotification_MessageWithoutId_IsSkipped(string? id)
    {
        // An empty id is not a usable dedupe key downstream, and AddMessage would throw on null.
        var store = new Mock<IMessageStore>();
        var controller = CreateController(store);

        var result = controller.ReceiveNotification(new BridgeWebhookPayload
        {
            Messages = [new WebhookMessage { Id = id!, From = "+1234", Type = "text" }]
        });

        Assert.IsType<OkResult>(result);
        store.Verify(s => s.AddMessage(It.IsAny<StoredMessage>()), Times.Never);
    }

    [Fact]
    public void ReceiveNotification_MessageWithoutSender_IsSkipped()
    {
        var store = new Mock<IMessageStore>();
        var controller = CreateController(store);

        controller.ReceiveNotification(new BridgeWebhookPayload
        {
            Messages = [new WebhookMessage { Id = "wamid.x", From = "", Type = "text" }]
        });

        store.Verify(s => s.AddMessage(It.IsAny<StoredMessage>()), Times.Never);
    }

    [Fact]
    public void ReceiveNotification_MissingType_DefaultsToText()
    {
        var store = new Mock<IMessageStore>();
        StoredMessage? captured = null;
        store.Setup(s => s.AddMessage(It.IsAny<StoredMessage>()))
            .Callback<StoredMessage>(m => captured = m);

        var controller = CreateController(store);
        controller.ReceiveNotification(new BridgeWebhookPayload
        {
            Messages = [new WebhookMessage { Id = "wamid.y", From = "+1234", Type = "" }]
        });

        Assert.NotNull(captured);
        Assert.Equal("text", captured.MessageType);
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

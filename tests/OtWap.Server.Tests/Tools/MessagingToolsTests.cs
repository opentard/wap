using System.Text.Json;
using Moq;
using OtWap.Server.MessageStore;
using OtWap.Server.Tools;
using OtWap.Server.WhatsApp;
using OtWap.Server.WhatsApp.Models;

namespace OtWap.Server.Tests.Tools;

public class MessagingToolsTests
{
    private static SendMessageResponse MakeResponse(string id) => new()
    {
        Messages = [new MessageIdEntry { Id = id }]
    };

    [Fact]
    public async Task SendTextMessage_CallsClientAndReturnsMessageId()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        mockClient.Setup(c => c.SendTextMessageAsync("+1234", "Hi", It.IsAny<CancellationToken>()))
            .ReturnsAsync(MakeResponse("wamid.abc"));
        var mockStore = new Mock<IMessageStore>();

        var tools = new MessagingTools(mockClient.Object, mockStore.Object);
        var result = await tools.SendTextMessage("+1234", "Hi");

        var json = JsonDocument.Parse(result);
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("wamid.abc", json.RootElement.GetProperty("messageId").GetString());

        mockClient.Verify(c => c.SendTextMessageAsync("+1234", "Hi", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void ReceiveMessages_QueriesStoreByPhone()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        var mockStore = new Mock<IMessageStore>();
        var messages = new List<StoredMessage>
        {
            new()
            {
                MessageId = "1", FromPhoneNumber = "+1234", SenderName = "Test",
                MessageType = "text", TextBody = "Hello", ReceivedAt = DateTimeOffset.UtcNow
            }
        };
        mockStore.Setup(s => s.GetMessages("+1234", null)).Returns(messages);

        var tools = new MessagingTools(mockClient.Object, mockStore.Object);
        var result = tools.ReceiveMessages("+1234");

        var json = JsonDocument.Parse(result);
        Assert.Equal(1, json.RootElement.GetProperty("count").GetInt32());
        Assert.Equal(1, json.RootElement.GetProperty("messages").GetArrayLength());
    }

    [Fact]
    public void ReceiveMessages_WithSince_ParsesAndPassesDate()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        var mockStore = new Mock<IMessageStore>();
        mockStore.Setup(s => s.GetMessages("+1234", It.IsAny<DateTimeOffset?>()))
            .Returns(new List<StoredMessage>());

        var tools = new MessagingTools(mockClient.Object, mockStore.Object);
        var result = tools.ReceiveMessages("+1234", "2025-01-01T00:00:00Z");

        mockStore.Verify(s => s.GetMessages("+1234", It.Is<DateTimeOffset?>(
            d => d.HasValue && d.Value.Year == 2025)), Times.Once);
    }

    [Fact]
    public void ReceiveAllMessages_QueriesStoreWithoutPhoneFilter()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        var mockStore = new Mock<IMessageStore>();
        mockStore.Setup(s => s.GetMessages(null, null)).Returns(new List<StoredMessage>());

        var tools = new MessagingTools(mockClient.Object, mockStore.Object);
        var result = tools.ReceiveAllMessages();

        var json = JsonDocument.Parse(result);
        Assert.Equal(0, json.RootElement.GetProperty("count").GetInt32());
        mockStore.Verify(s => s.GetMessages(null, null), Times.Once);
    }
}

using System.Text.Json;
using Moq;
using OtWap.Server.MessageStore;
using OtWap.Server.Tools;

namespace OtWap.Server.Tests.Tools;

public class LinkUserToolsTests
{
    private static StoredMessage MakeMessage(string from, string name) => new()
    {
        MessageId = Guid.NewGuid().ToString(),
        FromPhoneNumber = from,
        SenderName = name,
        MessageType = "text",
        TextBody = "Hi",
        ReceivedAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public void LinkWhatsAppUser_ValidPhone_WithHistory_ReturnsLinkedWithName()
    {
        var store = new Mock<IMessageStore>();
        store.Setup(s => s.GetMessages("+14155552671", null))
            .Returns(new List<StoredMessage>
            {
                MakeMessage("+14155552671", "Alice"),
                MakeMessage("+14155552671", "Alice Smith")
            });

        var tools = new LinkUserTools(store.Object);
        var result = tools.LinkWhatsAppUser("+14155552671");

        var json = JsonDocument.Parse(result);
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("linked", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("Alice Smith", json.RootElement.GetProperty("displayName").GetString());
        Assert.Equal(2, json.RootElement.GetProperty("messageCount").GetInt32());
    }

    [Fact]
    public void LinkWhatsAppUser_ValidPhone_NoHistory_ReturnsLinkedNoHistory()
    {
        var store = new Mock<IMessageStore>();
        store.Setup(s => s.GetMessages("+14155552671", null))
            .Returns(new List<StoredMessage>());

        var tools = new LinkUserTools(store.Object);
        var result = tools.LinkWhatsAppUser("+14155552671");

        var json = JsonDocument.Parse(result);
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("linked_no_history", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(0, json.RootElement.GetProperty("messageCount").GetInt32());
    }

    [Theory]
    [InlineData("1234567890")]
    [InlineData("+0123")]
    [InlineData("")]
    [InlineData("not-a-number")]
    [InlineData("+")]
    public void LinkWhatsAppUser_InvalidPhone_ReturnsError(string badNumber)
    {
        var store = new Mock<IMessageStore>();
        var tools = new LinkUserTools(store.Object);
        var result = tools.LinkWhatsAppUser(badNumber);

        var json = JsonDocument.Parse(result);
        Assert.False(json.RootElement.GetProperty("success").GetBoolean());
        Assert.True(json.RootElement.TryGetProperty("error", out _));
    }

    [Theory]
    [InlineData("+14155552671")]
    [InlineData("+447911123456")]
    [InlineData("+8613800138000")]
    public void LinkWhatsAppUser_ValidPhoneFormats_Accepted(string validNumber)
    {
        var store = new Mock<IMessageStore>();
        store.Setup(s => s.GetMessages(validNumber, null))
            .Returns(new List<StoredMessage>());

        var tools = new LinkUserTools(store.Object);
        var result = tools.LinkWhatsAppUser(validNumber);

        var json = JsonDocument.Parse(result);
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
    }
}

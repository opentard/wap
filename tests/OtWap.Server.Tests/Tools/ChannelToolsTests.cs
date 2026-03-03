using System.Text.Json;
using Moq;
using OtWap.Server.MessageStore;
using OtWap.Server.Tools;
using OtWap.Server.WhatsApp;
using OtWap.Server.WhatsApp.Models;

namespace OtWap.Server.Tests.Tools;

public class ChannelToolsTests
{
    private static SendMessageResponse MakeResponse(string id) => new()
    {
        Messages = [new MessageIdEntry { Id = id }]
    };

    [Fact]
    public async Task ListGroups_ReturnsGroupsFromClient()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        mockClient.Setup(c => c.ListGroupsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<GroupInfo>
            {
                new() { Id = "g1", Name = "Group One" },
                new() { Id = "g2", Name = "Group Two" }
            });
        var mockStore = new Mock<IMessageStore>();

        var tools = new ChannelTools(mockClient.Object, mockStore.Object);
        var result = await tools.ListGroups();

        var json = JsonDocument.Parse(result);
        Assert.Equal(2, json.RootElement.GetProperty("count").GetInt32());
        Assert.Equal(2, json.RootElement.GetProperty("groups").GetArrayLength());
    }

    [Fact]
    public async Task SendGroupMessage_DelegatesToClient()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        mockClient.Setup(c => c.SendGroupTextMessageAsync("grp-1", "Hello group", It.IsAny<CancellationToken>()))
            .ReturnsAsync(MakeResponse("wamid.grp1"));
        var mockStore = new Mock<IMessageStore>();

        var tools = new ChannelTools(mockClient.Object, mockStore.Object);
        var result = await tools.SendGroupMessage("grp-1", "Hello group");

        var json = JsonDocument.Parse(result);
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("wamid.grp1", json.RootElement.GetProperty("messageId").GetString());
    }

    [Fact]
    public void ReceiveGroupMessages_QueriesStoreByGroupId()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        var mockStore = new Mock<IMessageStore>();
        mockStore.Setup(s => s.GetGroupMessages("grp-1", null))
            .Returns(new List<StoredMessage>
            {
                new()
                {
                    MessageId = "m1", FromPhoneNumber = "+1234", SenderName = "User",
                    MessageType = "text", TextBody = "Hi", GroupId = "grp-1",
                    ReceivedAt = DateTimeOffset.UtcNow
                }
            });

        var tools = new ChannelTools(mockClient.Object, mockStore.Object);
        var result = tools.ReceiveGroupMessages("grp-1");

        var json = JsonDocument.Parse(result);
        Assert.Equal(1, json.RootElement.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task JoinDirectMessageChannel_SendsInitialMessage()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        mockClient.Setup(c => c.SendTextMessageAsync("+9876", "Hey there!", It.IsAny<CancellationToken>()))
            .ReturnsAsync(MakeResponse("wamid.dm1"));
        var mockStore = new Mock<IMessageStore>();

        var tools = new ChannelTools(mockClient.Object, mockStore.Object);
        var result = await tools.JoinDirectMessageChannel("+9876", "Hey there!");

        var json = JsonDocument.Parse(result);
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("direct", json.RootElement.GetProperty("channel").GetString());
        Assert.Equal("+9876", json.RootElement.GetProperty("phoneNumber").GetString());
        Assert.Equal("wamid.dm1", json.RootElement.GetProperty("messageId").GetString());
    }

    [Fact]
    public void ReceiveGroupMessages_WithSince_PassesFilter()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        var mockStore = new Mock<IMessageStore>();
        mockStore.Setup(s => s.GetGroupMessages("grp-1", It.IsAny<DateTimeOffset?>()))
            .Returns(new List<StoredMessage>());

        var tools = new ChannelTools(mockClient.Object, mockStore.Object);
        tools.ReceiveGroupMessages("grp-1", "2025-06-01T00:00:00Z");

        mockStore.Verify(s => s.GetGroupMessages("grp-1", It.Is<DateTimeOffset?>(
            d => d.HasValue && d.Value.Year == 2025)), Times.Once);
    }
}

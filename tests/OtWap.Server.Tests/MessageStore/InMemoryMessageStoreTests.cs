using OtWap.Server.MessageStore;

namespace OtWap.Server.Tests.MessageStore;

public class InMemoryMessageStoreTests
{
    private static StoredMessage MakeMessage(
        string id,
        string from,
        DateTimeOffset receivedAt,
        string? groupId = null,
        string? mediaId = null) => new()
    {
        MessageId = id,
        FromPhoneNumber = from,
        SenderName = $"User {from}",
        MessageType = mediaId is not null ? "image" : "text",
        TextBody = mediaId is null ? "Hello" : null,
        MediaId = mediaId,
        GroupId = groupId,
        ReceivedAt = receivedAt
    };

    [Fact]
    public void AddMessage_And_GetById_ReturnsMessage()
    {
        var store = new InMemoryMessageStore();
        var msg = MakeMessage("1", "+1111", DateTimeOffset.UtcNow);

        store.AddMessage(msg);

        var result = store.GetMessageById("1");
        Assert.NotNull(result);
        Assert.Equal("+1111", result.FromPhoneNumber);
    }

    [Fact]
    public void GetMessageById_NotFound_ReturnsNull()
    {
        var store = new InMemoryMessageStore();
        Assert.Null(store.GetMessageById("nonexistent"));
    }

    [Fact]
    public void AddMessage_DuplicateId_DoesNotOverwrite()
    {
        var store = new InMemoryMessageStore();
        var msg1 = MakeMessage("1", "+1111", DateTimeOffset.UtcNow);
        var msg2 = MakeMessage("1", "+2222", DateTimeOffset.UtcNow);

        store.AddMessage(msg1);
        store.AddMessage(msg2);

        var result = store.GetMessageById("1");
        Assert.Equal("+1111", result!.FromPhoneNumber);
    }

    [Fact]
    public void GetMessages_NoFilter_ReturnsAllOrderedByTime()
    {
        var store = new InMemoryMessageStore();
        var now = DateTimeOffset.UtcNow;

        store.AddMessage(MakeMessage("2", "+2222", now.AddMinutes(1)));
        store.AddMessage(MakeMessage("1", "+1111", now));

        var result = store.GetMessages();
        Assert.Equal(2, result.Count);
        Assert.Equal("1", result[0].MessageId);
        Assert.Equal("2", result[1].MessageId);
    }

    [Fact]
    public void GetMessages_FilterByPhone_ReturnsOnlyMatching()
    {
        var store = new InMemoryMessageStore();
        var now = DateTimeOffset.UtcNow;

        store.AddMessage(MakeMessage("1", "+1111", now));
        store.AddMessage(MakeMessage("2", "+2222", now));
        store.AddMessage(MakeMessage("3", "+1111", now.AddMinutes(1)));

        var result = store.GetMessages(fromPhoneNumber: "+1111");
        Assert.Equal(2, result.Count);
        Assert.All(result, m => Assert.Equal("+1111", m.FromPhoneNumber));
    }

    [Fact]
    public void GetMessages_FilterBySince_ReturnsOnlyRecent()
    {
        var store = new InMemoryMessageStore();
        var now = DateTimeOffset.UtcNow;

        store.AddMessage(MakeMessage("1", "+1111", now.AddHours(-2)));
        store.AddMessage(MakeMessage("2", "+1111", now.AddMinutes(-5)));

        var result = store.GetMessages(since: now.AddHours(-1));
        Assert.Single(result);
        Assert.Equal("2", result[0].MessageId);
    }

    [Fact]
    public void GetMessages_FilterByPhoneAndSince_CombinesFilters()
    {
        var store = new InMemoryMessageStore();
        var now = DateTimeOffset.UtcNow;

        store.AddMessage(MakeMessage("1", "+1111", now.AddHours(-2)));
        store.AddMessage(MakeMessage("2", "+1111", now.AddMinutes(-5)));
        store.AddMessage(MakeMessage("3", "+2222", now));

        var result = store.GetMessages("+1111", now.AddHours(-1));
        Assert.Single(result);
        Assert.Equal("2", result[0].MessageId);
    }

    [Fact]
    public void GetGroupMessages_FiltersCorrectly()
    {
        var store = new InMemoryMessageStore();
        var now = DateTimeOffset.UtcNow;

        store.AddMessage(MakeMessage("1", "+1111", now, groupId: "group-a"));
        store.AddMessage(MakeMessage("2", "+2222", now, groupId: "group-b"));
        store.AddMessage(MakeMessage("3", "+3333", now.AddMinutes(1), groupId: "group-a"));

        var result = store.GetGroupMessages("group-a");
        Assert.Equal(2, result.Count);
        Assert.All(result, m => Assert.Equal("group-a", m.GroupId));
    }

    [Fact]
    public void GetGroupMessages_WithSince_FiltersByTime()
    {
        var store = new InMemoryMessageStore();
        var now = DateTimeOffset.UtcNow;

        store.AddMessage(MakeMessage("1", "+1111", now.AddHours(-2), groupId: "group-a"));
        store.AddMessage(MakeMessage("2", "+2222", now, groupId: "group-a"));

        var result = store.GetGroupMessages("group-a", now.AddHours(-1));
        Assert.Single(result);
        Assert.Equal("2", result[0].MessageId);
    }

    [Fact]
    public void PurgeOlderThan_RemovesOldMessages()
    {
        var store = new InMemoryMessageStore();
        var now = DateTimeOffset.UtcNow;

        store.AddMessage(MakeMessage("1", "+1111", now.AddHours(-3)));
        store.AddMessage(MakeMessage("2", "+2222", now));

        store.PurgeOlderThan(TimeSpan.FromHours(1));

        Assert.Null(store.GetMessageById("1"));
        Assert.NotNull(store.GetMessageById("2"));
    }

    [Fact]
    public void GetMessages_EmptyStore_ReturnsEmptyList()
    {
        var store = new InMemoryMessageStore();
        var result = store.GetMessages();
        Assert.Empty(result);
    }
}

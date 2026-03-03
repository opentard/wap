namespace OtWap.Server.MessageStore;

public interface IMessageStore
{
    void AddMessage(StoredMessage message);

    IReadOnlyList<StoredMessage> GetMessages(
        string? fromPhoneNumber = null,
        DateTimeOffset? since = null);

    IReadOnlyList<StoredMessage> GetGroupMessages(
        string groupId,
        DateTimeOffset? since = null);

    StoredMessage? GetMessageById(string messageId);

    void PurgeOlderThan(TimeSpan age);
}

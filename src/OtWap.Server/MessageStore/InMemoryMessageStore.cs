using System.Collections.Concurrent;

namespace OtWap.Server.MessageStore;

public class InMemoryMessageStore : IMessageStore
{
    private readonly ConcurrentDictionary<string, StoredMessage> _messages = new();

    public void AddMessage(StoredMessage message)
    {
        // An id-less message would key on "" and, because TryAdd never overwrites, that one entry
        // would then swallow every later id-less message for the lifetime of the process.
        if (string.IsNullOrWhiteSpace(message.MessageId))
            return;

        _messages.TryAdd(message.MessageId, message);
    }

    public IReadOnlyList<StoredMessage> GetMessages(
        string? fromPhoneNumber = null,
        DateTimeOffset? since = null)
    {
        var query = _messages.Values.AsEnumerable();

        if (fromPhoneNumber is not null)
            query = query.Where(m => m.FromPhoneNumber == fromPhoneNumber);

        if (since is not null)
            query = query.Where(m => m.ReceivedAt >= since.Value);

        return query.OrderBy(m => m.ReceivedAt).ToList();
    }

    public IReadOnlyList<StoredMessage> GetGroupMessages(
        string groupId,
        DateTimeOffset? since = null)
    {
        var query = _messages.Values.Where(m => m.GroupId == groupId);

        if (since is not null)
            query = query.Where(m => m.ReceivedAt >= since.Value);

        return query.OrderBy(m => m.ReceivedAt).ToList();
    }

    public StoredMessage? GetMessageById(string messageId)
    {
        _messages.TryGetValue(messageId, out var msg);
        return msg;
    }

    public void PurgeOlderThan(TimeSpan age)
    {
        var cutoff = DateTimeOffset.UtcNow - age;
        var toRemove = _messages
            .Where(kv => kv.Value.ReceivedAt < cutoff)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var key in toRemove)
            _messages.TryRemove(key, out _);
    }
}

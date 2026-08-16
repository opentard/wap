using Microsoft.Extensions.Options;
using OtWap.Server.Configuration;

namespace OtWap.Server.MessageStore;

/// <summary>
/// Applies the store's retention policy on a timer.
/// <para>
/// <see cref="IMessageStore.PurgeOlderThan"/> existed but nothing ever called it, so the in-memory
/// store grew for the entire lifetime of the process — every message body and media reference the
/// bridge ever forwarded, retained forever.
/// </para>
/// </summary>
public class MessageRetentionWorker : BackgroundService
{
    private readonly IMessageStore _store;
    private readonly WhatsAppOptions _options;
    private readonly ILogger<MessageRetentionWorker> _logger;

    public MessageRetentionWorker(
        IMessageStore store,
        IOptions<WhatsAppOptions> options,
        ILogger<MessageRetentionWorker> logger)
    {
        _store = store;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retention = TimeSpan.FromHours(_options.MessageRetentionHours);
        var interval = TimeSpan.FromMinutes(_options.RetentionSweepMinutes);

        _logger.LogInformation(
            "Message retention: keeping {Hours}h, sweeping every {Minutes}m",
            _options.MessageRetentionHours, _options.RetentionSweepMinutes);

        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                _store.PurgeOlderThan(retention);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Message retention sweep failed");
            }
        }
    }
}

namespace OtWap.Server.Configuration;

public class WhatsAppOptions
{
    public const string SectionName = "WhatsApp";

    public string BridgeUrl { get; set; } = "http://localhost:3001";

    /// <summary>
    /// Shared secret the bridge sidecar must present in the <c>X-Webhook-Token</c> header.
    /// Empty disables the check, which lets anyone who can reach the server inject messages that
    /// the agent will treat as genuine WhatsApp traffic.
    /// </summary>
    public string WebhookVerifyToken { get; set; } = string.Empty;

    /// <summary>How long received messages are kept in the in-memory store.</summary>
    public int MessageRetentionHours { get; set; } = 24;

    /// <summary>How often the retention sweep runs.</summary>
    public int RetentionSweepMinutes { get; set; } = 30;
}

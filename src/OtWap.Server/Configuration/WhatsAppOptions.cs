namespace OtWap.Server.Configuration;

public class WhatsAppOptions
{
    public const string SectionName = "WhatsApp";

    public string BridgeUrl { get; set; } = "http://localhost:3001";
    public string WebhookVerifyToken { get; set; } = string.Empty;
}

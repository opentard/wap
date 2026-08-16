using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using OtWap.Server.Configuration;
using OtWap.Server.MessageStore;
using OtWap.Server.WhatsApp;

var builder = WebApplication.CreateBuilder(args);

// Configuration from environment variables (WHATSAPP__BRIDGEURL, etc.)
builder.Services.Configure<WhatsAppOptions>(
    builder.Configuration.GetSection(WhatsAppOptions.SectionName));

// WhatsApp HTTP client pointing to the Baileys bridge sidecar
builder.Services.AddHttpClient<IWhatsAppClient, WhatsAppClient>((sp, client) =>
{
    var options = sp.GetRequiredService<IOptions<WhatsAppOptions>>().Value;
    client.BaseAddress = new Uri(options.BridgeUrl.TrimEnd('/') + "/");
    client.DefaultRequestHeaders.Accept.Add(
        new MediaTypeWithQualityHeaderValue("application/json"));
});

// Named HTTP client for AuthTools to call bridge auth endpoints
builder.Services.AddHttpClient("BridgeClient", (sp, client) =>
{
    var options = sp.GetRequiredService<IOptions<WhatsAppOptions>>().Value;
    client.BaseAddress = new Uri(options.BridgeUrl.TrimEnd('/') + "/");
});

// In-memory message store (singleton — survives across requests)
builder.Services.AddSingleton<IMessageStore, InMemoryMessageStore>();

// Applies the retention policy so the store does not grow without bound
builder.Services.AddHostedService<MessageRetentionWorker>();

// MCP server with HTTP transport
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new()
        {
            Name = "ot-wap-whatsapp",
            Version = "1.0.0"
        };
    })
    .WithHttpTransport()
    .WithToolsFromAssembly();

// Controllers for webhook endpoint
builder.Services.AddControllers();

var app = builder.Build();

// MCP endpoint
app.MapMcp("/mcp");

// Webhook and API controllers
app.MapControllers();

// Health check
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

if (string.IsNullOrEmpty(
        app.Services.GetRequiredService<IOptions<WhatsAppOptions>>().Value.WebhookVerifyToken))
{
    app.Services.GetRequiredService<ILoggerFactory>()
        .CreateLogger("OtWap.Startup")
        .LogWarning(
            "WHATSAPP__WEBHOOKVERIFYTOKEN is not set — /webhooks/whatsapp accepts unauthenticated " +
            "message injection from anyone who can reach this server.");
}

app.Run();

// Make Program accessible for integration tests
public partial class Program { }

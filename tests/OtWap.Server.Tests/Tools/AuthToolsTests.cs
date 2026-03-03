using System.Net;
using System.Net.Http.Json;
using Moq;
using OtWap.Server.Tests.Helpers;
using OtWap.Server.Tools;

namespace OtWap.Server.Tests.Tools;

public class AuthToolsTests
{
    private static AuthTools CreateAuthTools(MockHttpMessageHandler handler)
    {
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:3001/")
        };

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("BridgeClient")).Returns(http);

        return new AuthTools(factory.Object);
    }

    [Fact]
    public async Task GetWhatsAppQrCode_ReturnsQrResponse()
    {
        var handler = new MockHttpMessageHandler((req, _) =>
        {
            Assert.Contains("api/auth/qr", req.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { status = "qr_ready", qr = "data:image/png;base64,abc" })
            });
        });

        var tools = CreateAuthTools(handler);
        var result = await tools.GetWhatsAppQrCode();

        Assert.Contains("qr_ready", result);
        Assert.Contains("base64", result);
    }

    [Fact]
    public async Task GetWhatsAppStatus_ReturnsStatusResponse()
    {
        var handler = new MockHttpMessageHandler((req, _) =>
        {
            Assert.Contains("api/auth/status", req.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { status = "connected", phoneNumber = "+1234" })
            });
        });

        var tools = CreateAuthTools(handler);
        var result = await tools.GetWhatsAppStatus();

        Assert.Contains("connected", result);
    }

    [Fact]
    public async Task WhatsAppLogout_ReturnsSuccess()
    {
        var handler = new MockHttpMessageHandler((req, _) =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Contains("api/auth/logout", req.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { success = true })
            });
        });

        var tools = CreateAuthTools(handler);
        var result = await tools.WhatsAppLogout();

        Assert.Contains("success", result);
        Assert.Contains("true", result);
    }
}

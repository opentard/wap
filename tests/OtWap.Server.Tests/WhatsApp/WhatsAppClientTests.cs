using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OtWap.Server.Configuration;
using OtWap.Server.Tests.Helpers;
using OtWap.Server.WhatsApp;

namespace OtWap.Server.Tests.WhatsApp;

public class WhatsAppClientTests
{
    private static WhatsAppOptions DefaultOptions => new()
    {
        BridgeUrl = "http://localhost:3001"
    };

    private static WhatsAppClient CreateClient(MockHttpMessageHandler handler)
    {
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:3001/")
        };
        return new WhatsAppClient(http, Options.Create(DefaultOptions));
    }

    private static HttpResponseMessage SuccessMessageResponse(string messageId = "wamid.123")
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                messages = new[] { new { id = messageId } }
            })
        };
    }

    [Fact]
    public async Task SendTextMessageAsync_PostsCorrectPayload()
    {
        string? capturedBody = null;
        var handler = new MockHttpMessageHandler(async (req, _) =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync();
            return SuccessMessageResponse();
        });

        var client = CreateClient(handler);
        var result = await client.SendTextMessageAsync("+14155552671", "Hello world");

        Assert.Equal("wamid.123", result.MessageId);
        Assert.Single(handler.ReceivedRequests);

        var request = handler.ReceivedRequests[0];
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Contains("api/messages/send-text", request.RequestUri!.ToString());

        Assert.NotNull(capturedBody);
        var json = JsonDocument.Parse(capturedBody);
        Assert.Equal("+14155552671", json.RootElement.GetProperty("to").GetString());
        Assert.Equal("Hello world", json.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task SendMediaMessageAsync_PostsCorrectPayload()
    {
        string? capturedBody = null;
        var handler = new MockHttpMessageHandler(async (req, _) =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync();
            return SuccessMessageResponse("wamid.media456");
        });

        var client = CreateClient(handler);
        var result = await client.SendMediaMessageAsync(
            "+14155552671", "document", "https://example.com/file.pdf", "My doc", "file.pdf");

        Assert.Equal("wamid.media456", result.MessageId);

        Assert.NotNull(capturedBody);
        var json = JsonDocument.Parse(capturedBody);
        Assert.Equal("+14155552671", json.RootElement.GetProperty("to").GetString());
        Assert.Equal("document", json.RootElement.GetProperty("mediaType").GetString());
        Assert.Equal("https://example.com/file.pdf", json.RootElement.GetProperty("mediaUrl").GetString());
        Assert.Equal("My doc", json.RootElement.GetProperty("caption").GetString());
        Assert.Equal("file.pdf", json.RootElement.GetProperty("filename").GetString());
    }

    [Fact]
    public async Task SendMediaByIdAsync_PostsCorrectPayload()
    {
        string? capturedBody = null;
        var handler = new MockHttpMessageHandler(async (req, _) =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync();
            return SuccessMessageResponse("wamid.byid789");
        });

        var client = CreateClient(handler);
        var result = await client.SendMediaByIdAsync(
            "+14155552671", "image", "media-id-123", "Photo caption");

        Assert.Equal("wamid.byid789", result.MessageId);

        Assert.NotNull(capturedBody);
        var json = JsonDocument.Parse(capturedBody);
        Assert.Equal("+14155552671", json.RootElement.GetProperty("to").GetString());
        Assert.Equal("image", json.RootElement.GetProperty("mediaType").GetString());
        Assert.Equal("media-id-123", json.RootElement.GetProperty("mediaId").GetString());
        Assert.Equal("Photo caption", json.RootElement.GetProperty("caption").GetString());
    }

    [Fact]
    public async Task UploadMediaAsync_PostsMultipartForm()
    {
        var handler = new MockHttpMessageHandler((req, _) =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Contains("api/media/upload", req.RequestUri!.ToString());
            Assert.IsType<MultipartFormDataContent>(req.Content);

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { id = "uploaded-media-id" })
            });
        });

        var client = CreateClient(handler);
        var result = await client.UploadMediaAsync(
            new byte[] { 1, 2, 3 }, "application/pdf", "test.pdf");

        Assert.Equal("uploaded-media-id", result.MediaId);
    }

    [Fact]
    public async Task DownloadMediaAsync_FetchesBinaryDirectly()
    {
        var testData = new byte[] { 10, 20, 30, 40, 50 };

        var handler = new MockHttpMessageHandler((req, _) =>
        {
            Assert.Contains("api/media/media-id-abc/download", req.RequestUri!.ToString());
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(testData)
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            response.Content.Headers.ContentDisposition =
                new ContentDispositionHeaderValue("attachment") { FileName = "photo.jpg" };
            return Task.FromResult(response);
        });

        var client = CreateClient(handler);
        var (data, mimeType, fileName) = await client.DownloadMediaAsync("media-id-abc");

        Assert.Equal(testData, data);
        Assert.Equal("image/jpeg", mimeType);
        Assert.Equal("photo.jpg", fileName);
        Assert.Single(handler.ReceivedRequests);
    }

    [Fact]
    public async Task SendGroupTextMessageAsync_PostsCorrectPayload()
    {
        string? capturedBody = null;
        var handler = new MockHttpMessageHandler(async (req, _) =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync();
            return SuccessMessageResponse("wamid.group123");
        });

        var client = CreateClient(handler);
        var result = await client.SendGroupTextMessageAsync("group-id-xyz", "Hello group");

        Assert.Equal("wamid.group123", result.MessageId);

        Assert.NotNull(capturedBody);
        var json = JsonDocument.Parse(capturedBody);
        Assert.Equal("group-id-xyz", json.RootElement.GetProperty("groupId").GetString());
        Assert.Equal("Hello group", json.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task ListGroupsAsync_ParsesDataArray()
    {
        var handler = new MockHttpMessageHandler((req, _) =>
        {
            Assert.Contains("api/groups", req.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    data = new[]
                    {
                        new { id = "g1", name = "Group One", admin = (string?)"admin1" },
                        new { id = "g2", name = "Group Two", admin = (string?)null }
                    }
                })
            });
        });

        var client = CreateClient(handler);
        var groups = await client.ListGroupsAsync();

        Assert.Equal(2, groups.Count);
        Assert.Equal("g1", groups[0].Id);
        Assert.Equal("Group One", groups[0].Name);
        Assert.Equal("g2", groups[1].Id);
    }

    [Fact]
    public async Task SendTextMessageAsync_ServerError_Throws()
    {
        var handler = new MockHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));

        var client = CreateClient(handler);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => client.SendTextMessageAsync("+1234", "fail"));
    }
}

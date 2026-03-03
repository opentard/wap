using System.Text.Json;
using Moq;
using OtWap.Server.MessageStore;
using OtWap.Server.Tools;
using OtWap.Server.WhatsApp;
using OtWap.Server.WhatsApp.Models;

namespace OtWap.Server.Tests.Tools;

public class FileToolsTests
{
    private static SendMessageResponse MakeResponse(string id) => new()
    {
        Messages = [new MessageIdEntry { Id = id }]
    };

    [Fact]
    public async Task SendFile_DelegatesToSendMediaMessage()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        mockClient.Setup(c => c.SendMediaMessageAsync(
                "+1234", "document", "https://example.com/file.pdf", "My doc", "file.pdf",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(MakeResponse("wamid.file1"));
        var mockStore = new Mock<IMessageStore>();

        var tools = new FileTools(mockClient.Object, mockStore.Object);
        var result = await tools.SendFile(
            "+1234", "document", "https://example.com/file.pdf", "My doc", "file.pdf");

        var json = JsonDocument.Parse(result);
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("wamid.file1", json.RootElement.GetProperty("messageId").GetString());
    }

    [Fact]
    public async Task UploadAndSendFile_UploadsAndSendsByMediaId()
    {
        var fileBytes = new byte[] { 1, 2, 3, 4, 5 };
        var base64 = Convert.ToBase64String(fileBytes);

        var mockClient = new Mock<IWhatsAppClient>();
        mockClient.Setup(c => c.UploadMediaAsync(
                It.Is<byte[]>(b => b.SequenceEqual(fileBytes)),
                "application/pdf", "report.pdf",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MediaUploadResponse { MediaId = "uploaded-123" });

        mockClient.Setup(c => c.SendMediaByIdAsync(
                "+1234", "document", "uploaded-123", null, "report.pdf",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(MakeResponse("wamid.upload1"));

        var mockStore = new Mock<IMessageStore>();

        var tools = new FileTools(mockClient.Object, mockStore.Object);
        var result = await tools.UploadAndSendFile("+1234", base64, "application/pdf", "report.pdf");

        var json = JsonDocument.Parse(result);
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("uploaded-123", json.RootElement.GetProperty("mediaId").GetString());
        Assert.Equal("wamid.upload1", json.RootElement.GetProperty("messageId").GetString());
    }

    [Fact]
    public async Task DownloadReceivedFile_ReturnsBase64Content()
    {
        var testData = new byte[] { 10, 20, 30, 40, 50 };

        var mockClient = new Mock<IWhatsAppClient>();
        mockClient.Setup(c => c.DownloadMediaAsync("media-xyz", It.IsAny<CancellationToken>()))
            .ReturnsAsync((testData, "image/png", "photo.png"));
        var mockStore = new Mock<IMessageStore>();

        var tools = new FileTools(mockClient.Object, mockStore.Object);
        var result = await tools.DownloadReceivedFile("media-xyz");

        var json = JsonDocument.Parse(result);
        Assert.Equal("photo.png", json.RootElement.GetProperty("fileName").GetString());
        Assert.Equal("image/png", json.RootElement.GetProperty("mimeType").GetString());
        Assert.Equal(5, json.RootElement.GetProperty("sizeBytes").GetInt32());

        var returnedBase64 = json.RootElement.GetProperty("base64Content").GetString();
        Assert.Equal(testData, Convert.FromBase64String(returnedBase64!));
    }

    [Fact]
    public void ListReceivedFiles_OnlyReturnsMessagesWithMedia()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        var mockStore = new Mock<IMessageStore>();
        mockStore.Setup(s => s.GetMessages(null, null))
            .Returns(new List<StoredMessage>
            {
                new()
                {
                    MessageId = "1", FromPhoneNumber = "+1234", SenderName = "User",
                    MessageType = "text", TextBody = "Hello",
                    ReceivedAt = DateTimeOffset.UtcNow
                },
                new()
                {
                    MessageId = "2", FromPhoneNumber = "+1234", SenderName = "User",
                    MessageType = "image", MediaId = "media-abc", MediaMimeType = "image/jpeg",
                    ReceivedAt = DateTimeOffset.UtcNow
                },
                new()
                {
                    MessageId = "3", FromPhoneNumber = "+5678", SenderName = "User2",
                    MessageType = "document", MediaId = "media-def", MediaMimeType = "application/pdf",
                    ReceivedAt = DateTimeOffset.UtcNow
                }
            });

        var tools = new FileTools(mockClient.Object, mockStore.Object);
        var result = tools.ListReceivedFiles();

        var json = JsonDocument.Parse(result);
        Assert.Equal(2, json.RootElement.GetProperty("count").GetInt32());
    }

    [Fact]
    public void ListReceivedFiles_WithPhoneFilter_FiltersCorrectly()
    {
        var mockClient = new Mock<IWhatsAppClient>();
        var mockStore = new Mock<IMessageStore>();
        mockStore.Setup(s => s.GetMessages("+1234", null))
            .Returns(new List<StoredMessage>
            {
                new()
                {
                    MessageId = "2", FromPhoneNumber = "+1234", SenderName = "User",
                    MessageType = "image", MediaId = "media-abc",
                    ReceivedAt = DateTimeOffset.UtcNow
                }
            });

        var tools = new FileTools(mockClient.Object, mockStore.Object);
        var result = tools.ListReceivedFiles(fromPhoneNumber: "+1234");

        var json = JsonDocument.Parse(result);
        Assert.Equal(1, json.RootElement.GetProperty("count").GetInt32());
        mockStore.Verify(s => s.GetMessages("+1234", null), Times.Once);
    }

    [Fact]
    public async Task UploadAndSendFile_ImageMimeType_UsesImageMediaType()
    {
        var base64 = Convert.ToBase64String(new byte[] { 1 });

        var mockClient = new Mock<IWhatsAppClient>();
        mockClient.Setup(c => c.UploadMediaAsync(
                It.IsAny<byte[]>(), "image/png", "pic.png", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MediaUploadResponse { MediaId = "img-123" });
        mockClient.Setup(c => c.SendMediaByIdAsync(
                "+1234", "image", "img-123", null, "pic.png", It.IsAny<CancellationToken>()))
            .ReturnsAsync(MakeResponse("wamid.img"));

        var mockStore = new Mock<IMessageStore>();

        var tools = new FileTools(mockClient.Object, mockStore.Object);
        await tools.UploadAndSendFile("+1234", base64, "image/png", "pic.png");

        mockClient.Verify(c => c.SendMediaByIdAsync(
            "+1234", "image", "img-123", null, "pic.png", It.IsAny<CancellationToken>()), Times.Once);
    }
}

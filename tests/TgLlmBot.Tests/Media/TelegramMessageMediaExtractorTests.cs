using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class TelegramMessageMediaExtractorTests
{
    private static Message NewMessage()
    {
        return new()
        {
            Id = 1,
            Chat = new() { Id = -100, Type = ChatType.Supergroup },
            Date = DateTime.UtcNow
        };
    }

    [Fact]
    public void Animation_IsNotDuplicatedByBackwardCompatibleDocument()
    {
        var message = NewMessage();
        message.Animation = new() { FileId = "anim", FileUniqueId = "anim-u", Duration = 3, MimeType = "video/mp4", FileSize = 1000 };
        message.Document = new() { FileId = "anim", FileUniqueId = "anim-u", MimeType = "video/mp4", FileSize = 1000 };

        var media = TelegramMessageMediaExtractor.Extract(message);

        var single = Assert.Single(media);
        Assert.Equal(DbMediaKind.Animation, single.Kind);
        Assert.Equal(DbMediaRecognitionStatus.Pending, single.Status);
        Assert.Equal(1000, single.FileSize);
        Assert.Equal(3, single.Duration);
    }

    [Fact]
    public void Document_IsDescribedByMetadataOnly()
    {
        var message = NewMessage();
        message.Document = new() { FileId = "doc", FileUniqueId = "doc-u", FileName = "report.pdf", MimeType = "application/pdf", FileSize = 1_258_291 };

        var media = TelegramMessageMediaExtractor.Extract(message);

        var single = Assert.Single(media);
        Assert.Equal(DbMediaKind.Document, single.Kind);
        Assert.Equal(DbMediaRecognitionStatus.Unsupported, single.Status);
        Assert.False(single.HasShowableFile);
        Assert.Equal("report.pdf", single.FileName);
        Assert.NotNull(single.ShortDescription);
        Assert.Contains("report.pdf", single.ShortDescription, StringComparison.Ordinal);
        Assert.Contains("application/pdf", single.ShortDescription, StringComparison.Ordinal);
        Assert.Contains("1,2 МБ", single.ShortDescription, StringComparison.Ordinal);
    }

    [Fact]
    public void Voice_KeepsDurationInDescription()
    {
        var message = NewMessage();
        message.Voice = new() { FileId = "v", FileUniqueId = "v-u", Duration = 42, MimeType = "audio/ogg" };

        var single = Assert.Single(TelegramMessageMediaExtractor.Extract(message));

        Assert.Equal(DbMediaKind.Voice, single.Kind);
        Assert.Contains("0:42", single.ShortDescription, StringComparison.Ordinal);
    }

    [Fact]
    public void Venue_IsNotDuplicatedByItsLocation()
    {
        var message = NewMessage();
        var location = new Location { Latitude = 55.75, Longitude = 37.61 };
        message.Venue = new() { Location = location, Title = "Кафе", Address = "Тверская, 1" };
        message.Location = location;

        var single = Assert.Single(TelegramMessageMediaExtractor.Extract(message));

        Assert.Equal(DbMediaKind.Location, single.Kind);
        Assert.Contains("Кафе", single.ShortDescription, StringComparison.Ordinal);
    }

    [Fact]
    public void Contact_DoesNotStorePhoneNumber()
    {
        var message = NewMessage();
        message.Contact = new() { FirstName = "Иван", LastName = "Петров", PhoneNumber = "+79990001122" };

        var single = Assert.Single(TelegramMessageMediaExtractor.Extract(message));

        Assert.Equal(DbMediaKind.Contact, single.Kind);
        Assert.DoesNotContain("79990001122", single.ShortDescription, StringComparison.Ordinal);
    }

    [Fact]
    public void Photo_KeepsFileSize()
    {
        var message = NewMessage();
        message.Photo =
        [
            new() { FileId = "small", FileUniqueId = "s", Width = 90, Height = 60, FileSize = 1_000 },
            new() { FileId = "big", FileUniqueId = "b", Width = 1280, Height = 853, FileSize = 120_000 }
        ];

        var single = Assert.Single(TelegramMessageMediaExtractor.Extract(message));

        Assert.Equal("big", single.DownloadFileId);
        Assert.Equal(120_000, single.FileSize);
    }
}

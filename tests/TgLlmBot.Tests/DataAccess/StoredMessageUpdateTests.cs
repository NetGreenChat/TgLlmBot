using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.DataAccess;

public class StoredMessageUpdateTests
{
    private static readonly DateTime Sent = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void LiveLocationEdit_UpdatesStoredCoordinates()
    {
        var existing = Row(Message(static x => x.Location = Location(55.75, 37.61)));
        var stored = Assert.Single(existing.Media);

        StoredMessageUpdate.Apply(existing, Row(Message(static x => x.Location = Location(55.80, 37.70))));

        // Та же строка вложения, но с новыми координатами
        Assert.Same(stored, Assert.Single(existing.Media));
        Assert.Equal("трансляция геопозиции, координаты 55.8, 37.7", stored.ShortDescription);
        Assert.Equal(DbMediaRecognitionStatus.Unsupported, stored.Status);
    }

    [Fact]
    public void ChecklistEdit_UpdatesStoredTasks()
    {
        var existing = Row(Message(static x => x.Checklist = Checklist("Покупки", "хлеб")));

        StoredMessageUpdate.Apply(existing, Row(Message(static x => x.Checklist = Checklist("Покупки", "хлеб", "молоко"))));

        var media = Assert.Single(existing.Media);
        Assert.Equal(DbMediaKind.Other, media.Kind);
        Assert.Equal("чек-лист «Покупки», пункты: «хлеб», «молоко»", media.ShortDescription);
    }

    [Fact]
    public void CaptionEdit_KeepsReadyDescriptionOfSamePhoto()
    {
        var existing = Row(Message(static x => x.Photo = Photo("p1")));
        var photo = Assert.Single(existing.Media);
        photo.Status = DbMediaRecognitionStatus.Ready;
        photo.ShortDescription = "Кот на подоконнике";
        var edited = Message(static x => x.Photo = Photo("p1"));
        edited.Caption = "Новая подпись";

        StoredMessageUpdate.Apply(existing, Row(edited));

        Assert.Equal("Новая подпись", existing.Caption);
        Assert.Same(photo, Assert.Single(existing.Media));
        Assert.Equal(DbMediaRecognitionStatus.Ready, photo.Status);
        Assert.Equal("Кот на подоконнике", photo.ShortDescription);
    }

    [Fact]
    public void ReplacedPhoto_IsRecreatedForRecognition()
    {
        var existing = Row(Message(static x => x.Photo = Photo("p1")));
        var old = Assert.Single(existing.Media);
        old.Status = DbMediaRecognitionStatus.Ready;
        old.ShortDescription = "Кот на подоконнике";

        StoredMessageUpdate.Apply(existing, Row(Message(static x => x.Photo = Photo("p2"))));

        var media = Assert.Single(existing.Media);
        Assert.NotSame(old, media);
        Assert.Equal("p2", media.FileUniqueId);
        Assert.Equal(DbMediaRecognitionStatus.Pending, media.Status);
        Assert.Null(media.ShortDescription);
    }

    private static Message Message(Action<Message> configure)
    {
        var message = new Message
        {
            Id = 42,
            Date = Sent,
            Chat = new()
            {
                Id = -100,
                Type = ChatType.Supergroup
            },
            From = new()
            {
                Id = 1001,
                FirstName = "Иван"
            }
        };
        configure(message);
        return message;
    }

    /// <summary>
    ///     Строка истории так, как её собирает хранилище: вложения - тем же извлекателем.
    /// </summary>
    private static DbChatMessage Row(Message message)
    {
        var row = new DbChatMessage(
            message.Id,
            message.Chat.Id,
            null,
            null,
            null,
            message.Date,
            message.From!.Id,
            null,
            message.From.FirstName,
            null,
            message.Text,
            message.Caption,
            false,
            null,
            DbCustomPromptScope.None,
            null);
        foreach (var media in TelegramMessageMediaExtractor.Extract(message))
        {
            row.Media.Add(media);
        }

        return row;
    }

    private static Location Location(double latitude, double longitude)
    {
        return new()
        {
            Latitude = latitude,
            Longitude = longitude,
            LivePeriod = 900
        };
    }

    private static Checklist Checklist(string title, params string[] tasks)
    {
        return new()
        {
            Title = title,
            Tasks = tasks.Select(static (text, index) => new ChecklistTask
            {
                Id = index + 1,
                Text = text
            }).ToArray()
        };
    }

    private static PhotoSize[] Photo(string fileUniqueId)
    {
        return
        [
            new()
            {
                FileId = fileUniqueId + "-id",
                FileUniqueId = fileUniqueId,
                Width = 800,
                Height = 600
            }
        ];
    }
}

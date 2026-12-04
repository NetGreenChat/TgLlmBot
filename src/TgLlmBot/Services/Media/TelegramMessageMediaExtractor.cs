using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Utils;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Достаёт из сообщения Telegram список вложений: то, что можно показать модели, и то,
///     от чего в истории останется только описание по метаданным.
/// </summary>
/// <remarks>
///     Telegram кладёт в одно сообщение не больше одного медиа-вложения: альбом приезжает
///     отдельными сообщениями с общим <see cref="Message.MediaGroupId" />. Метод всё равно возвращает
///     массив - так модель хранения не придётся менять, если у сообщения появится несколько вложений.
/// </remarks>
public static class TelegramMessageMediaExtractor
{
    /// <summary>
    ///     Пометка, с которой начинается описание по метаданным: модель должна понимать, что
    ///     содержимого она не видела и знает только то, что перечислено.
    /// </summary>
    private const string MetadataOnlyPrefix = "содержимое недоступно, известны только метаданные: ";

    public static DbChatMessageMedia[] Extract(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var result = new List<DbChatMessageMedia>(1);
        if (message.Photo?.Length > 0)
        {
            var photoSize = SelectPhotoSizeForLlm(message.Photo);
            if (photoSize is not null)
            {
                result.Add(new()
                {
                    Order = result.Count + 1,
                    Kind = DbMediaKind.Photo,
                    FileUniqueId = photoSize.FileUniqueId,
                    DownloadFileId = photoSize.FileId,
                    FileSize = photoSize.FileSize,
                    Status = DbMediaRecognitionStatus.Pending
                });
            }
        }

        if (message.Sticker is not null)
        {
            var sticker = message.Sticker;

            // Статический стикер - это WEBP, его можно скормить модели как есть. Анимированный
            // (TGS, gzip-нутый Lottie) разворачивается в кадры своими руками, видео (WEBM VP9)
            // уходит файлом целиком - декодирует его сервер модели. Превью держим на всякий
            // случай: если ни то, ни другое не выйдет, модель увидит хотя бы один кадр.
            result.Add(new()
            {
                Order = result.Count + 1,
                Kind = DbMediaKind.Sticker,
                // Идентификатор именно стикера, а не превью: кэш описаний должен склеивать
                // один и тот же стикер независимо от того, что мы в итоге скачали
                FileUniqueId = sticker.FileUniqueId,
                DownloadFileId = sticker.FileId,
                ThumbnailFileId = sticker.Thumbnail?.FileId,
                FileSize = sticker.FileSize,
                Emoji = sticker.Emoji,
                SetName = sticker.SetName,
                IsAnimated = sticker.IsAnimated || sticker.IsVideo,
                Status = DbMediaRecognitionStatus.Pending
            });
        }

        if (message.Animation is not null)
        {
            var animation = message.Animation;
            result.Add(new()
            {
                Order = result.Count + 1,
                Kind = DbMediaKind.Animation,
                FileUniqueId = animation.FileUniqueId,
                DownloadFileId = animation.FileId,
                ThumbnailFileId = animation.Thumbnail?.FileId,
                FileSize = animation.FileSize,
                FileName = animation.FileName,
                MimeType = animation.MimeType,
                Duration = animation.Duration,
                IsAnimated = true,
                Status = DbMediaRecognitionStatus.Pending
            });
        }

        if (message.Video is not null)
        {
            var video = message.Video;
            result.Add(new()
            {
                Order = result.Count + 1,
                Kind = DbMediaKind.Video,
                FileUniqueId = video.FileUniqueId,
                DownloadFileId = video.FileId,
                ThumbnailFileId = video.Thumbnail?.FileId,
                FileSize = video.FileSize,
                FileName = video.FileName,
                MimeType = video.MimeType,
                Duration = video.Duration,
                IsAnimated = true,
                Status = DbMediaRecognitionStatus.Pending
            });
        }

        if (message.VideoNote is not null)
        {
            // Круглое видеосообщение: для истории чата это такое же видео, только без подписи
            var videoNote = message.VideoNote;
            result.Add(new()
            {
                Order = result.Count + 1,
                Kind = DbMediaKind.Video,
                FileUniqueId = videoNote.FileUniqueId,
                DownloadFileId = videoNote.FileId,
                ThumbnailFileId = videoNote.Thumbnail?.FileId,
                FileSize = videoNote.FileSize,
                Duration = videoNote.Duration,
                IsAnimated = true,
                Status = DbMediaRecognitionStatus.Pending
            });
        }

        // Остальное модели не показать: в историю уходит описание по метаданным, чтобы модель
        // хотя бы знала, что и с каким именем было приложено
        if (message.Audio is not null)
        {
            var audio = message.Audio;
            var title = string.Join(" — ", new[] { audio.Performer, audio.Title }.Where(static x => !string.IsNullOrWhiteSpace(x)));
            result.Add(MetadataOnly(
                result.Count + 1,
                DbMediaKind.Audio,
                audio.FileUniqueId,
                audio.FileSize,
                audio.FileName,
                audio.MimeType,
                audio.Duration,
                DescribeFile(audio.FileName, title, audio.MimeType, audio.Duration, audio.FileSize)));
        }

        if (message.Voice is not null)
        {
            var voice = message.Voice;
            result.Add(MetadataOnly(
                result.Count + 1,
                DbMediaKind.Voice,
                voice.FileUniqueId,
                voice.FileSize,
                null,
                voice.MimeType,
                voice.Duration,
                DescribeFile(null, null, null, voice.Duration, voice.FileSize)));
        }

        // Гифку Telegram для обратной совместимости присылает ещё и документом - второй раз её
        // в историю не кладём
        if (message.Document is not null && message.Animation is null)
        {
            var document = message.Document;
            result.Add(MetadataOnly(
                result.Count + 1,
                DbMediaKind.Document,
                document.FileUniqueId,
                document.FileSize,
                document.FileName,
                document.MimeType,
                null,
                DescribeFile(document.FileName, null, document.MimeType, null, document.FileSize)));
        }

        if (message.Poll is not null)
        {
            var poll = message.Poll;
            var kind = poll.Type is PollType.Quiz ? "викторина" : "опрос";
            var options = string.Join(", ", poll.Options.Select(static x => $"«{x.Text}»"));
            result.Add(Described(
                result.Count + 1,
                DbMediaKind.Poll,
                poll.Id,
                $"{kind} «{poll.Question}», варианты ответа: {options}"));
        }

        if (message.Venue is not null)
        {
            var venue = message.Venue;
            result.Add(Described(
                result.Count + 1,
                DbMediaKind.Location,
                null,
                $"место «{venue.Title}», адрес: {venue.Address}, координаты {FormatCoordinates(venue.Location)}"));
        }
        else if (message.Location is not null)
        {
            var live = message.Location.LivePeriod is > 0 ? "трансляция геопозиции, " : string.Empty;
            result.Add(Described(
                result.Count + 1,
                DbMediaKind.Location,
                null,
                $"{live}координаты {FormatCoordinates(message.Location)}"));
        }

        if (message.Contact is not null)
        {
            // Телефон в историю не кладём: модели он ни к чему, а персональные данные - лишний риск
            var contact = message.Contact;
            var name = string.Join(' ', new[] { contact.FirstName, contact.LastName }.Where(static x => !string.IsNullOrWhiteSpace(x)));
            result.Add(Described(result.Count + 1, DbMediaKind.Contact, null, $"контакт «{name}»"));
        }

        if (message.Dice is not null)
        {
            result.Add(Described(
                result.Count + 1,
                DbMediaKind.Other,
                null,
                $"бросок {message.Dice.Emoji}, выпало {message.Dice.Value.ToString(CultureInfo.InvariantCulture)}"));
        }

        if (message.Checklist is not null)
        {
            var checklist = message.Checklist;
            var tasks = string.Join(", ", checklist.Tasks.Select(static x => $"«{x.Text}»"));
            result.Add(Described(result.Count + 1, DbMediaKind.Other, null, $"чек-лист «{checklist.Title}», пункты: {tasks}"));
        }

        if (message.Game is not null)
        {
            result.Add(Described(result.Count + 1, DbMediaKind.Other, null, $"игра «{message.Game.Title}»"));
        }

        if (message.Story is not null)
        {
            var from = message.Story.Chat.Title ?? message.Story.Chat.Username ?? message.Story.Chat.FirstName;
            result.Add(Described(
                result.Count + 1,
                DbMediaKind.Other,
                null,
                string.IsNullOrWhiteSpace(from) ? "пересланная история" : $"пересланная история из «{from}»"));
        }

        if (message.PaidMedia is not null)
        {
            result.Add(Described(result.Count + 1, DbMediaKind.Other, null, "платный контент, содержимое недоступно"));
        }

        if (message.Invoice is not null)
        {
            result.Add(Described(result.Count + 1, DbMediaKind.Other, null, "счёт на оплату"));
        }

        return result.ToArray();
    }

    /// <summary>
    ///     Telegram отдаёт картинку в нескольких разрешениях. Берём самое крупное,
    ///     ориентируясь на большую из сторон, чтобы не потерять детали у вертикальных скриншотов.
    /// </summary>
    private static PhotoSize? SelectPhotoSizeForLlm(PhotoSize[] photo)
    {
        var photoSize = photo.MaxBy(x => x.Width);
        if (photoSize is null)
        {
            return null;
        }

        if (photoSize.Width > photoSize.Height)
        {
            return photoSize;
        }

        return photo.MaxBy(x => x.Height);
    }

    /// <summary>
    ///     Файл, который модели не показать: в историю уходит только описание по метаданным.
    /// </summary>
    private static DbChatMessageMedia MetadataOnly(
        int order,
        DbMediaKind kind,
        string fileUniqueId,
        long? fileSize,
        string? fileName,
        string? mimeType,
        int? duration,
        string description)
    {
        return new()
        {
            Order = order,
            Kind = kind,
            FileUniqueId = fileUniqueId,
            FileSize = fileSize,
            FileName = Clean(fileName, 256),
            MimeType = Clean(mimeType, 128),
            Duration = duration,
            ShortDescription = Clean(description, MediaDescriptionLimits.ShortMaxLength),
            Status = DbMediaRecognitionStatus.Unsupported
        };
    }

    /// <summary>
    ///     Содержимое без файла (опрос, геопозиция, контакт и т.п.): в историю уходит его текстовое описание.
    /// </summary>
    private static DbChatMessageMedia Described(int order, DbMediaKind kind, string? uniqueId, string description)
    {
        return new()
        {
            Order = order,
            Kind = kind,
            // Колонка обязательная, а у опроса или геопозиции файла нет - ставим условный идентификатор
            FileUniqueId = Clean(uniqueId, 64) ?? kind.ToString(),
            ShortDescription = Clean(description, MediaDescriptionLimits.ShortMaxLength),
            Status = DbMediaRecognitionStatus.Unsupported
        };
    }

    private static string DescribeFile(string? fileName, string? title, string? mimeType, int? duration, long? fileSize)
    {
        var parts = new List<string>(5);
        if (!string.IsNullOrWhiteSpace(title))
        {
            parts.Add($"«{title}»");
        }

        if (!string.IsNullOrWhiteSpace(fileName))
        {
            parts.Add($"файл «{fileName}»");
        }

        if (!string.IsNullOrWhiteSpace(mimeType))
        {
            parts.Add($"тип {mimeType}");
        }

        if (duration is > 0)
        {
            parts.Add($"длительность {FormatDuration(duration.Value)}");
        }

        if (fileSize is > 0)
        {
            parts.Add($"размер {FormatSize(fileSize.Value)}");
        }

        return parts.Count is 0
            ? "содержимое недоступно"
            : MetadataOnlyPrefix + string.Join(", ", parts);
    }

    private static string FormatDuration(int seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    private static string FormatSize(long bytes)
    {
        const double kb = 1024;
        const double mb = kb * 1024;
        const double gb = mb * 1024;
        var (value, unit) = bytes switch
        {
            >= (long) gb => (bytes / gb, "ГБ"),
            >= (long) mb => (bytes / mb, "МБ"),
            >= (long) kb => (bytes / kb, "КБ"),
            _ => (bytes, "Б")
        };
        return $"{value.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',')} {unit}";
    }

    private static string FormatCoordinates(Location location)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{location.Latitude:0.#####}, {location.Longitude:0.#####}");
    }

    private static string? Clean(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var sanitized = SurrogatePairSanitizer.SanitizeInvalidUtf16(value.Trim());
        return sanitized is null ? null : TextTruncation.Truncate(sanitized, maxLength);
    }
}

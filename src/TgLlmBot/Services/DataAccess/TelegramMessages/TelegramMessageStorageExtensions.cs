using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TgLlmBot.DataAccess.Models;

namespace TgLlmBot.Services.DataAccess.TelegramMessages;

public static class TelegramMessageStorageExtensions
{
    /// <summary>
    ///     Записывает ещё не описанным вложениям сохранённого сообщения описание, которое известно
    ///     заранее, - и они сразу готовы (<see cref="DbMediaRecognitionStatus.Ready" />).
    /// </summary>
    /// <remarks>
    ///     Так бот описывает собственные встроенные картинки: что на них, он знает и сам, и
    ///     отдавать их vision-модели незачем - подчистка берёт только ещё не описанные вложения.
    /// </remarks>
    /// <param name="storage">История чата.</param>
    /// <param name="message">Только что сохранённое сообщение - вложения с идентификаторами из базы.</param>
    /// <param name="description">Что изображено на вложении.</param>
    /// <param name="cancellationToken">Токен отмены.</param>
    /// <returns>Сколько вложений получили описание.</returns>
    public static async Task<int> DescribeMediaAsync(
        this ITelegramMessageStorage storage,
        DbChatMessage message,
        string description,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        var media = message.Media
            .Where(static x => x.Status is DbMediaRecognitionStatus.Pending)
            .ToArray();
        if (media.Length is 0)
        {
            return 0;
        }

        foreach (var item in media)
        {
            item.ShortDescription = description;
            item.Status = DbMediaRecognitionStatus.Ready;
        }

        await storage.UpdateMediaAsync(media, cancellationToken);
        return media.Length;
    }
}

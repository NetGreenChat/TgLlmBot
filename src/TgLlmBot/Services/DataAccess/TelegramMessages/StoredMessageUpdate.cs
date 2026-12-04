using System;
using System.Linq;
using TgLlmBot.DataAccess.Models;

namespace TgLlmBot.Services.DataAccess.TelegramMessages;

/// <summary>
///     Как правка сообщения или повторная доставка апдейта переносится в уже сохранённую строку истории.
/// </summary>
public static class StoredMessageUpdate
{
    /// <summary>
    ///     Переносит в сохранённую строку то, что могло измениться: правку текста, подписи или
    ///     вложений и свежие данные об авторе.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Вложения пересоздаются, только если поменялся сам набор файлов: иначе повторная
    ///         доставка апдейта или правка одного текста стёрли бы уже готовые описания.
    ///     </para>
    ///     <para>
    ///         У вложения без файла - геопозиции, опроса, контакта, чек-листа - идентификатор файла
    ///         условный и от правки не меняется, а всё его содержимое лежит в описании, снятом прямо
    ///         с сообщения. Живая геопозиция или отмеченный пункт чек-листа меняют именно описание -
    ///         его и обновляем.
    ///     </para>
    /// </remarks>
    /// <param name="existing">Сохранённая строка - отслеживаемая сущность, изменения уходят в неё.</param>
    /// <param name="incoming">Строка, собранная из свежей версии сообщения.</param>
    public static void Apply(DbChatMessage existing, DbChatMessage incoming)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(incoming);
        existing.MessageThreadId = incoming.MessageThreadId;
        existing.ReplyToMessageId = incoming.ReplyToMessageId;
        existing.ReplyToQuoteText = incoming.ReplyToQuoteText;
        existing.FromUserId = incoming.FromUserId;
        existing.FromUsername = incoming.FromUsername;
        existing.FromFirstName = incoming.FromFirstName;
        existing.FromLastName = incoming.FromLastName;
        existing.Text = incoming.Text;
        existing.Caption = incoming.Caption;
        existing.MediaGroupId = incoming.MediaGroupId;
        if (incoming.EditDate is not null)
        {
            existing.EditDate = incoming.EditDate;
        }

        var existingMedia = existing.Media.OrderBy(static x => x.Order).ToArray();
        var incomingMedia = incoming.Media.OrderBy(static x => x.Order).ToArray();
        var sameFiles = existingMedia
            .Select(static x => (x.Kind, x.FileUniqueId))
            .SequenceEqual(incomingMedia.Select(static x => (x.Kind, x.FileUniqueId)));
        if (!sameFiles)
        {
            // Связь обязательная, поэтому убранные из коллекции вложения EF удалит как сирот
            existing.Media.Clear();
            foreach (var media in incoming.Media)
            {
                existing.Media.Add(media);
            }

            return;
        }

        // Файлы те же: описания, которые для них уже готовы или готовятся, остаются
        for (var i = 0; i < existingMedia.Length; i++)
        {
            var incomingItem = incomingMedia[i];
            if (!HasNoFile(incomingItem))
            {
                continue;
            }

            var existingItem = existingMedia[i];
            existingItem.ShortDescription = incomingItem.ShortDescription;
            existingItem.Status = incomingItem.Status;
        }
    }

    /// <summary>
    ///     Вложение без файла: всё, что о нём известно, - текстовое описание, снятое прямо с
    ///     сообщения (см. <see cref="DbMediaKind" />).
    /// </summary>
    private static bool HasNoFile(DbChatMessageMedia media)
    {
        return media.Kind is DbMediaKind.Poll or DbMediaKind.Location or DbMediaKind.Contact or DbMediaKind.Other;
    }
}

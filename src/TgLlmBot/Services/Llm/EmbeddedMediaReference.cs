using System;
using TgLlmBot.DataAccess.Models;

namespace TgLlmBot.Services.Llm;

/// <summary>
///     Вложение сообщения из истории, которое в этом запросе приложено нативно - медиа-частью.
/// </summary>
/// <remarks>
///     <para>
///         Так бывает с сообщением, на которое отвечают: оно ещё в окне истории, а его вложения уже
///         уехали в запрос сами по себе. Если описания у такого вложения ещё нет, в истории на его
///         месте стоит ссылка на медиа-часть, а не состояние описания: иначе модель смотрела бы на
///         картинку и тут же читала, что её описание ещё готовится, - путалась и пересказывала
///         служебный статус пользователю.
///     </para>
///     <para>
///         Готовое описание остаётся на месте: оно не мешает, а его подмена меняла бы середину истории,
///         и сервер модели считал бы заново всё, что идёт после неё.
///     </para>
/// </remarks>
public sealed class EmbeddedMediaReference
{
    /// <param name="messageId">Сообщение чата, к которому приложено вложение.</param>
    /// <param name="mediaOrder">Порядковый номер вложения в этом сообщении (<see cref="DbChatMessageMedia.Order" />).</param>
    /// <param name="partNumber">Номер медиа-части запроса, начиная с 1.</param>
    /// <param name="isStaticPreview">Вместо движущегося вложения приложено только его статическое превью.</param>
    public EmbeddedMediaReference(int messageId, int mediaOrder, int partNumber, bool isStaticPreview)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(partNumber, 1);
        MessageId = messageId;
        MediaOrder = mediaOrder;
        PartNumber = partNumber;
        IsStaticPreview = isStaticPreview;
    }

    /// <summary>
    ///     Сообщение чата, к которому приложено вложение.
    /// </summary>
    public int MessageId { get; }

    /// <summary>
    ///     Порядковый номер вложения в сообщении (<see cref="DbChatMessageMedia.Order" />).
    /// </summary>
    public int MediaOrder { get; }

    /// <summary>
    ///     Номер медиа-части запроса, начиная с 1.
    /// </summary>
    public int PartNumber { get; }

    /// <summary>
    ///     Вместо движущегося вложения приложено только его статическое превью.
    /// </summary>
    public bool IsStaticPreview { get; }
}

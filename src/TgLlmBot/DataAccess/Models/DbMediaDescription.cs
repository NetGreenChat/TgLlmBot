using System;

namespace TgLlmBot.DataAccess.Models;

/// <summary>
///     Кэш описаний вложений, ключ - чат и стабильный идентификатор файла в Telegram.
/// </summary>
/// <remarks>
///     Один и тот же мем или стикер прилетает в чат десятки раз. Модель тратит на картинку
///     заметно больше времени, чем стоит поход в базу, поэтому повторы описываются один раз.
///     Кэш у каждого чата свой: описание пишется с оглядкой на историю чата, и в чужой чат
///     её подробности попадать не должны.
/// </remarks>
public class DbMediaDescription
{
    public DbMediaDescription()
    {
    }

    public DbMediaDescription(long chatId, string fileUniqueId, string description, bool isFallback, DateTime createdAt)
    {
        ChatId = chatId;
        FileUniqueId = fileUniqueId;
        Description = description;
        IsFallback = isFallback;
        CreatedAt = createdAt;
    }

    /// <summary>
    ///     Чат, в истории которого описание было снято.
    /// </summary>
    public long ChatId { get; set; }

    public string FileUniqueId { get; set; } = default!;
    public string Description { get; set; } = default!;

    /// <summary>
    ///     Описание снято со статического превью, а не с самого файла: с основным файлом
    ///     в тот раз не сложилось.
    /// </summary>
    /// <remarks>
    ///     Такое описание держится в кэше только до первой удачной попытки разглядеть сам файл:
    ///     иначе один сбой рендеринга навсегда оставил бы анимированный стикер одним кадром.
    /// </remarks>
    public bool IsFallback { get; set; }

    public DateTime CreatedAt { get; set; }
}

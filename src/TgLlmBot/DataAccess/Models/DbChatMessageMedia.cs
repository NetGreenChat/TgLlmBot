using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace TgLlmBot.DataAccess.Models;

/// <summary>
///     Метаданные одного вложения сообщения: что это, откуда качать и что на нём изображено.
/// </summary>
/// <remarks>
///     Отдельная таблица, привязанная к сообщению внешним ключом с каскадным удалением: чистка
///     старой истории сносит сообщения массовой операцией, и вложения должна убирать сама база.
///     В историю чата вложение попадает сжатым описанием (<see cref="ShortDescription" />):
///     само оно уезжает в запрос к модели только пока сообщение, к которому приложено, ещё
///     актуально, а в памяти навсегда остаётся текст.
/// </remarks>
public class DbChatMessageMedia
{
    public Guid Id { get; set; }

    /// <summary>
    ///     Сообщение, к которому приложено вложение.
    /// </summary>
    public Guid ChatMessageId { get; set; }

    /// <summary>
    ///     Порядковый номер вложения внутри сообщения, начиная с 1.
    /// </summary>
    public int Order { get; set; }

    /// <summary>
    ///     Вид вложения.
    /// </summary>
    public DbMediaKind Kind { get; set; }

    /// <summary>
    ///     Стабильный идентификатор файла в Telegram. Не меняется между пересылками,
    ///     поэтому используется ключом кэша описаний (<see cref="DbMediaDescription" />) -
    ///     кэшируются при этом только стикеры.
    /// </summary>
    public string FileUniqueId { get; set; } = default!;

    /// <summary>
    ///     Идентификатор основного файла вложения - картинки, стикера, гифки или видео, -
    ///     который нужно скачать, чтобы показать вложение модели.
    ///     Пусто, если показывать нечего.
    /// </summary>
    public string? DownloadFileId { get; set; }

    /// <summary>
    ///     Идентификатор статического превью, которое Telegram отдаёт к стикерам, гифкам и видео.
    ///     Подстраховка на случай, когда с основным файлом не сложилось: анимация не отрисовалась,
    ///     формат не опознался или файл слишком большой, чтобы показывать его модели целиком.
    /// </summary>
    public string? ThumbnailFileId { get; set; }

    /// <summary>
    ///     Модели есть что показать: у вложения нашёлся хоть какой-то файл - свой или превью.
    /// </summary>
    [NotMapped]
    public bool HasShowableFile =>
        !string.IsNullOrEmpty(DownloadFileId) || !string.IsNullOrEmpty(ThumbnailFileId);

    /// <summary>
    ///     Эмодзи, которому соответствует стикер.
    /// </summary>
    public string? Emoji { get; set; }

    /// <summary>
    ///     Название стикерпака, из которого пришёл стикер.
    /// </summary>
    public string? SetName { get; set; }

    /// <summary>
    ///     Вложение движется: анимированный (TGS) или видео (WEBM) стикер, гифка или видео.
    /// </summary>
    public bool IsAnimated { get; set; }

    /// <summary>
    ///     Размер основного файла в байтах, как его сообщил Telegram. Пусто, если Telegram размер не прислал.
    /// </summary>
    /// <remarks>
    ///     По нему заранее, без скачивания, понятно, что файл не отдаст Bot API (больше 20 МБ)
    ///     или что он не влезет в запрос к модели.
    /// </remarks>
    public long? FileSize { get; set; }

    /// <summary>
    ///     Имя файла - у документов и аудио.
    /// </summary>
    public string? FileName { get; set; }

    /// <summary>
    ///     MIME-тип файла, как его сообщил Telegram.
    /// </summary>
    public string? MimeType { get; set; }

    /// <summary>
    ///     Длительность в секундах - у видео, гифок, аудио и голосовых сообщений.
    /// </summary>
    public int? Duration { get; set; }

    /// <summary>
    ///     Сколько раз вложение уже брались описывать. Счётчик растёт до начала работы - и если
    ///     обработка уронит процесс, после рестарта вложение не будет перезапускаться бесконечно.
    /// </summary>
    public int Attempts { get; set; }

    /// <summary>
    ///     Состояние обработки.
    /// </summary>
    public DbMediaRecognitionStatus Status { get; set; }

    /// <summary>
    ///     Компактное описание - то, что остаётся в истории чата.
    ///     Именно оно уходит в контекст LLM при каждом сообщении.
    /// </summary>
    public string? ShortDescription { get; set; }

    public DbChatMessage? Message { get; set; }
}

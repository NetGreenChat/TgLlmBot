using System;
using System.IO;

namespace TgLlmBot.Services.Resources;

/// <summary>
///     Картинка, зашитая в сборку бота (мемы, которыми он отвечает), вместе с описанием того,
///     что на ней изображено.
/// </summary>
/// <remarks>
///     Что нарисовано на своих картинках, бот знает заранее. Описание записывается вложению сразу
///     после отправки, и vision-модель на такие картинки не тратится - даже на эфемерную картинку
///     отказа по лимиту, которую иначе описывала бы заново при каждом отказе, в обход любого лимита.
/// </remarks>
public sealed class EmbeddedImage
{
    private readonly byte[] _content;

    internal EmbeddedImage(byte[] content, string fileName, string description)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        _content = content;
        FileName = fileName;
        Description = description;
    }

    /// <summary>
    ///     Имя файла, под которым картинка уходит в Telegram.
    /// </summary>
    public string FileName { get; }

    /// <summary>
    ///     Что изображено на картинке - одним абзацем, как описания вложений в истории чата.
    /// </summary>
    public string Description { get; }

    /// <summary>
    ///     Содержимое картинки: на каждую отправку - свой поток только для чтения.
    /// </summary>
    public Stream OpenRead()
    {
        return new MemoryStream(_content, false);
    }
}

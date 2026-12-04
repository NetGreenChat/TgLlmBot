using System;

namespace TgLlmBot.Commands.ChatWithLlm.Services;

/// <summary>
///     Сколько места в теле запроса к LLM осталось под вложения, приложенные медиа-частями.
/// </summary>
/// <remarks>
///     <para>
///         Сервер модели (vLLM) принимает тело запроса не больше 32 МиБ (33 554 432 байт): больше -
///         400 «length limit exceeded», а тело больше ~40 МБ он обрывает разрывом соединения.
///         Вложения уходят data-url в base64 (это чистый ASCII: символ - байт), и вместе с текстом
///         запроса им отведено <see cref="MaxRequestChars" />. Остаток лимита - запас на JSON,
///         описания инструментов и их результаты в следующих раундах tool-loop'а: результат
///         инструмента обрезается (<see cref="TgLlmBot.Services.Llm.LlmToolInvoker.DefaultMaxResultChars" />),
///         и в запас их влезают десятки.
///     </para>
///     <para>
///         Размер файла Telegram сообщает заранее, поэтому то, что заведомо не влезет (base64 -
///         это 4/3 размера файла), можно не качать вовсе.
///     </para>
/// </remarks>
public sealed class EmbeddedMediaBudget
{
    /// <summary>
    ///     Потолок тела запроса с вложениями: data-url плюс текст запроса, в байтах.
    /// </summary>
    public const long MaxRequestChars = 24_000_000;

    /// <summary>
    ///     Запас на начало data-url («data:video/mp4;base64,»).
    /// </summary>
    private const long DataUrlPrefixReserve = 64;

    /// <param name="textBytes">Сколько байт в теле запроса займёт его текст.</param>
    public EmbeddedMediaBudget(long textBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(textBytes);
        Limit = Math.Max(0, MaxRequestChars - textBytes);
        Remaining = Limit;
    }

    /// <summary>
    ///     Сколько всего отведено под вложения в этом запросе.
    /// </summary>
    public long Limit { get; }

    /// <summary>
    ///     Сколько ещё свободно.
    /// </summary>
    public long Remaining { get; private set; }

    /// <summary>
    ///     Сколько уже занято вложениями.
    /// </summary>
    public long Used => Limit - Remaining;

    /// <summary>
    ///     Длина data-url для файла такого размера: base64 - 4 символа на каждые 3 байта.
    /// </summary>
    public static long EstimateDataUrlChars(long fileSizeBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fileSizeBytes);
        return ((fileSizeBytes + 2) / 3 * 4) + DataUrlPrefixReserve;
    }

    /// <summary>
    ///     Может ли файл такого размера влезть в оставшееся место. Если размер неизвестен,
    ///     это станет ясно только после скачивания.
    /// </summary>
    public bool MayFit(long? fileSizeBytes)
    {
        return fileSizeBytes is not { } size || size < 0 || EstimateDataUrlChars(size) <= Remaining;
    }

    /// <summary>
    ///     Занимает место под готовый data-url, если оно есть.
    /// </summary>
    public bool TryConsume(long dataUrlChars)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(dataUrlChars);
        if (dataUrlChars > Remaining)
        {
            return false;
        }

        Remaining -= dataUrlChars;
        return true;
    }
}

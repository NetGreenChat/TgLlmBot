namespace TgLlmBot.Services.Telegram.Markdown;

/// <summary>
///     Конвертер обычного Markdown (так пишет LLM) в Telegram MarkdownV2.
/// </summary>
public interface ITelegramMarkdownConverter
{
    /// <summary>
    ///     Конвертирует Markdown в сообщения MarkdownV2 для отправки по одному.
    /// </summary>
    /// <param name="normalMarkdown">Исходный Markdown.</param>
    /// <param name="partLengthLimit">
    ///     Максимальная длина каждого сообщения в символах UTF-16 (не меньше 2). Больше 4096 (лимит Telegram) не бывает.
    /// </param>
    /// <returns>
    ///     Сообщения, каждое - самостоятельный корректный MarkdownV2 с видимым текстом. Пустой массив, если видимого
    ///     текста нет вовсе.
    /// </returns>
    string[] ConvertToPartedTelegramMarkdown(string normalMarkdown, int partLengthLimit);

    /// <summary>
    ///     Конвертирует Markdown в одно сообщение MarkdownV2 без ограничения длины (пустая строка, если видимого текста нет).
    /// </summary>
    /// <param name="normalMarkdown">Исходный Markdown.</param>
    string ConvertToSolidTelegramMarkdown(string normalMarkdown);
}

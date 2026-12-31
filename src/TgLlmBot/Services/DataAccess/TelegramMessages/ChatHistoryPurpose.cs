namespace TgLlmBot.Services.DataAccess.TelegramMessages;

/// <summary>
///     Для какого запроса к модели выбирается история чата. Начало окна у каждого вида запросов
///     своё (см. <see cref="ChatHistoryWindow" />).
/// </summary>
public enum ChatHistoryPurpose
{
    /// <summary>
    ///     Ответ бота на сообщение.
    /// </summary>
    Answer = 0,

    /// <summary>
    ///     Описание вложения для истории.
    /// </summary>
    MediaDescription = 1
}

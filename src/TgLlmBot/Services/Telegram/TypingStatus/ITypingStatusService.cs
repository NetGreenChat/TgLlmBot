namespace TgLlmBot.Services.Telegram.TypingStatus;

public interface ITypingStatusService
{
    /// <summary>
    ///     Просит держать статус "печатает" в чате, пока возвращённая область не будет остановлена.
    /// </summary>
    /// <remarks>
    ///     Чат печатает, пока жива хотя бы одна область. Остановка области идемпотентна и гасит
    ///     только собственную просьбу - чужие просьбы в том же чате она не трогает. Область можно
    ///     держать в <c>using</c>: её освобождение - та же остановка.
    /// </remarks>
    /// <param name="chatId">Чат.</param>
    /// <param name="messageThreadId">
    ///     Тема форума, в которой печатать, - только для настоящих тем (<c>Message.IsTopicMessage</c>):
    ///     в обычном чате <c>Message.MessageThreadId</c> - ветка реплаев, и передавать её нельзя.
    ///     Проще всего взять тему из сообщения, на которое бот отвечает:
    ///     <see cref="TypingStatusServiceExtensions.StartTyping(ITypingStatusService, global::Telegram.Bot.Types.Message)" />.
    /// </param>
    TypingScope StartTyping(long chatId, int? messageThreadId = null);
}

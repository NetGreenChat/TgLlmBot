using System;
using Microsoft.Extensions.Logging;

namespace TgLlmBot.Services.Telegram.TypingStatus;

public partial class TypingStatusService : ITypingStatusService
{
    private readonly ILogger<TypingStatusService> _logger;
    private readonly ITypingStatusQueues _queues;

    public TypingStatusService(ITypingStatusQueues queues, ILogger<TypingStatusService> logger)
    {
        ArgumentNullException.ThrowIfNull(queues);
        ArgumentNullException.ThrowIfNull(logger);
        _queues = queues;
        _logger = logger;
    }

    public TypingScope StartTyping(long chatId, int? messageThreadId = null)
    {
        var requestId = Guid.NewGuid();
        Enqueue(new(chatId, requestId, true, messageThreadId));
        return new(() => Enqueue(new(chatId, requestId, false, messageThreadId)));
    }

    private void Enqueue(TypingCommand command)
    {
        if (_queues.TryEnqueue(command.ChatId, command))
        {
            return;
        }

        if (_queues.IsCompleted)
        {
            // Приложение останавливается: очереди закрыты, воркеры печати остановлены, а статус
            // "печатает" Telegram погасит сам через несколько секунд - предупреждать не о чем
            Log.CommandSkippedOnShutdown(_logger, command.ChatId, command.IsTyping);
            return;
        }

        // Очереди без потолка, так что сюда попадает только чат без очереди. Молча терять
        // именно выключение нельзя: чат останется печатать
        Log.CommandNotEnqueued(_logger, command.ChatId, command.IsTyping);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "There is no active typing status queue for chat {ChatId}, typing={IsTyping} skipped")]
        public static partial void CommandNotEnqueued(ILogger logger, long chatId, bool isTyping);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Typing status queues are completed (application is stopping), typing={IsTyping} for chat {ChatId} skipped")]
        public static partial void CommandSkippedOnShutdown(ILogger logger, long chatId, bool isTyping);
    }
}

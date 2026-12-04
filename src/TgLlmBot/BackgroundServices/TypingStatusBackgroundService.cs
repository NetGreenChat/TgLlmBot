using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types.Enums;
using TgLlmBot.Services.Telegram.TypingStatus;

namespace TgLlmBot.BackgroundServices;

/// <summary>
///     Держит статус "печатает" в чатах, пока его просят держать.
/// </summary>
/// <remarks>
///     У каждого чата свой воркер и своя очередь команд. Внутри чата команды разбираются строго
///     по порядку: включение и выключение приходят парами, и стоило им разъехаться, как стоп
///     начинал обгонять свой старт - чат оставался печатающим навсегда. Между чатами общего нет
///     ничего: ни очереди, ни состояния, ни ожиданий, поэтому долгая отмена в одном чате
///     не задерживает остальные.
/// </remarks>
public partial class TypingStatusBackgroundService : BackgroundService
{
    /// <summary>
    ///     Как часто продлевать статус: Telegram держит его 5 секунд.
    /// </summary>
    private static readonly TimeSpan TypingInterval = TimeSpan.FromSeconds(4);

    private readonly ITelegramBotClient _bot;
    private readonly ILogger<TypingStatusBackgroundService> _logger;
    private readonly ITypingStatusQueues _queues;
    private readonly TimeProvider _timeProvider;

    public TypingStatusBackgroundService(
        ITypingStatusQueues queues,
        ITelegramBotClient bot,
        TimeProvider timeProvider,
        ILogger<TypingStatusBackgroundService> logger)
    {
        ArgumentNullException.ThrowIfNull(queues);
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _queues = queues;
        _bot = bot;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var readers = _queues.Readers;
        LogTypingStatusWorkerStarted(readers.Count);
        try
        {
            var workers = new List<Task>(readers.Count);
            foreach (var (chatId, reader) in readers)
            {
                // stoppingToken намеренно не передаётся в Task.Run - воркер сам обрабатывает отмену внутри
                workers.Add(Task.Run(() => ProcessChatQueueAsync(chatId, reader, stoppingToken), CancellationToken.None));
            }

            await Task.WhenAll(workers);
        }
        finally
        {
            LogTypingStatusWorkerStopped();
        }
    }

    /// <remarks>
    ///     Состояние печати чата живёт здесь, в локальных переменных воркера, и больше нигде:
    ///     трогать его может только этот цикл, поэтому ни блокировок, ни общих словарей не нужно.
    ///     Печать держится, пока есть хотя бы одна незакрытая просьба: в одном чате они приходят
    ///     от нескольких источников одновременно, и выключение одной не должно гасить остальные.
    ///     У каждой темы форума индикатор свой, поэтому и состояние - своё на каждую тему.
    /// </remarks>
    private async Task ProcessChatQueueAsync(
        long chatId,
        ChannelReader<TypingCommand> reader,
        CancellationToken stoppingToken)
    {
        // Ключ - тема форума; 0 - чат без темы
        var loops = new Dictionary<int, TypingLoop>();
        try
        {
            await foreach (var command in reader.ReadAllAsync(stoppingToken))
            {
                var topicKey = command.MessageThreadId ?? 0;
                if (!loops.TryGetValue(topicKey, out var loop))
                {
                    if (!command.IsTyping)
                    {
                        // Повторный стоп уже погашенной просьбы - штатный случай
                        continue;
                    }

                    loop = new();
                    loops.Add(topicKey, loop);
                }

                if (command.IsTyping)
                {
                    loop.Requests.Add(command.RequestId);
                }
                else
                {
                    // Повторный стоп той же просьбы - штатный случай, множество его просто не заметит
                    loop.Requests.Remove(command.RequestId);
                }

                // Уже печатаем или уже молчим - команда ничего не меняет
                if (loop.Requests.Count > 0 && !loop.IsRunning)
                {
                    var messageThreadId = command.MessageThreadId;
                    loop.Start(ct => RunTypingAsync(chatId, messageThreadId, ct), stoppingToken);
                }
                else if (loop.Requests.Count is 0)
                {
                    await loop.StopAsync();
                    loop.Dispose();
                    loops.Remove(topicKey);
                    LogRemovedTypingState(chatId, command.MessageThreadId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // graceful shutdown
        }
        finally
        {
            foreach (var loop in loops.Values)
            {
                await loop.StopAsync();
                loop.Dispose();
            }
        }
    }

    /// <remarks>
    ///     Цикл живёт до отмены. Временная неудача - таймаут, сетевая ошибка, лимит Telegram - только
    ///     логируется: раньше она выкидывала из цикла, и до следующей просьбы чат оставался без
    ///     индикатора, хотя ответ ещё генерировался. А вот отказ самого Telegram (бота выгнали из чата,
    ///     у него нет прав, темы нет) за 4 секунды не пройдёт - на нём цикл заканчивается, а не пишет
    ///     ошибку каждые 4 секунды до конца ответа.
    /// </remarks>
    private async Task RunTypingAsync(long chatId, int? messageThreadId, CancellationToken ct)
    {
        LogTypingActionStarted(chatId, messageThreadId);

        try
        {
            using var timer = new PeriodicTimer(TypingInterval, _timeProvider);
            do
            {
                if (!await TrySendTypingRequestAsync(chatId, messageThreadId, ct))
                {
                    return;
                }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException)
        {
            // цикл погасили
        }
    }

    /// <returns><see langword="false" />, если Telegram отказал так, что повторять бессмысленно.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task<bool> TrySendTypingRequestAsync(long chatId, int? messageThreadId, CancellationToken ct)
    {
        try
        {
            await _bot.SendChatAction(chatId, ChatAction.Typing, messageThreadId, cancellationToken: ct);
            LogTypingActionSent(chatId, messageThreadId);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiRequestException ex) when (ex.ErrorCode is 400 or 403)
        {
            LogTypingRejected(chatId, messageThreadId, ex.ErrorCode, ex.Message);
            return false;
        }
        catch (Exception ex)
        {
            LogFailedToSendChatAction(chatId, messageThreadId, ex);
            return true;
        }
    }

    [LoggerMessage(LogLevel.Information, "Typing Service Started with {ChatsCount} per-chat queues")]
    partial void LogTypingStatusWorkerStarted(int chatsCount);

    [LoggerMessage(LogLevel.Information, "Typing Service Stopped")]
    partial void LogTypingStatusWorkerStopped();

    [LoggerMessage(LogLevel.Debug, "Started typing loop for chat {ChatId}, topic {MessageThreadId}")]
    partial void LogTypingActionStarted(long chatId, int? messageThreadId);

    [LoggerMessage(LogLevel.Debug, "Stopped typing loop for chat {ChatId}, topic {MessageThreadId}")]
    partial void LogRemovedTypingState(long chatId, int? messageThreadId);

    [LoggerMessage(LogLevel.Trace, "Sent typing action to chat {ChatId}, topic {MessageThreadId}")]
    partial void LogTypingActionSent(long chatId, int? messageThreadId);

    [LoggerMessage(LogLevel.Warning, "Telegram rejected typing action for chat {ChatId}, topic {MessageThreadId} ({ErrorCode}: {Reason}); typing loop stopped")]
    partial void LogTypingRejected(long chatId, int? messageThreadId, int errorCode, string reason);

    [LoggerMessage(LogLevel.Warning, "Error sending typing action to chat {ChatId}, topic {MessageThreadId}")]
    partial void LogFailedToSendChatAction(long chatId, int? messageThreadId, Exception ex);

    /// <summary>
    ///     Цикл печати одной темы чата вместе с просьбами, которые его держат.
    /// </summary>
    private sealed class TypingLoop : IDisposable
    {
        private CancellationTokenSource? _cts;
        private Task? _loop;

        public HashSet<Guid> Requests { get; } = [];

        /// <summary>
        ///     Цикл запущен. Он мог и закончиться сам после отказа Telegram - тогда новые просьбы
        ///     его не перезапускают, пока все текущие не будут погашены.
        /// </summary>
        public bool IsRunning => _loop is not null;

        public void Dispose()
        {
            _cts?.Dispose();
            _cts = null;
        }

        public void Start(Func<CancellationToken, Task> run, CancellationToken stoppingToken)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            _loop = run(_cts.Token);
        }

        /// <summary>
        ///     Гасит цикл печати и дожидается его выхода, прежде чем освободить его токен.
        /// </summary>
        /// <remarks>
        ///     Ожидание здесь принципиально: освободить CTS раньше, чем цикл его отпустил, - значит
        ///     получить <see cref="ObjectDisposedException" /> из его же await. Ждём только свою тему.
        /// </remarks>
        public async Task StopAsync()
        {
            if (_cts is null || _loop is null)
            {
                return;
            }

            await _cts.CancelAsync();
            // RunTypingAsync не выпускает исключений наружу, так что ожидание безопасно
            await _loop;
            _loop = null;
        }
    }
}

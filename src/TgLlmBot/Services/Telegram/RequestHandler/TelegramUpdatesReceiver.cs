using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace TgLlmBot.Services.Telegram.RequestHandler;

/// <summary>
///     Приём апдейтов: подписывает обработчик на события <see cref="TelegramBotClient" /> и отписывает
///     его, как только приложение начинает останавливаться.
/// </summary>
/// <remarks>
///     <para>
///         В Telegram.Bot 22 приём апдейтов включает сама подписка на <see cref="TelegramBotClient.OnMessage" />
///         или <see cref="TelegramBotClient.OnUpdate" />, а выключает - отписка от обоих: тогда клиент отменяет
///         свой цикл <c>getUpdates</c>, в том числе запрос, который уже висит в long polling.
///     </para>
///     <para>
///         Поэтому подписка на апдейты одна - на <see cref="TelegramBotClient.OnUpdate" />, а сообщения
///         к обработчику направляет <see cref="DispatchUpdateAsync" />. Пока подписок было две, цикл приёма
///         запускался уже первой из них: если первый <c>getUpdates</c> успевал вернуться до второй,
///         сообщение уходило в обработчик прочих апдейтов, отбрасывалось там, и Telegram считал его
///         доставленным.
///     </para>
///     <para>
///         Остановка должна быть быстрой и не ждать, пока очереди дочитаются. Поэтому приём выключается
///         первым делом, по <see cref="IHostApplicationLifetime.ApplicationStopping" />: пока цикл
///         работал до конца остановки, он подтверждал Telegram апдейты, которые уже некому было
///         обработать, и они терялись. Апдейты, которые клиент получил, но не успел передать
///         обработчику, Telegram подтверждёнными не считает и отдаст после рестарта.
///     </para>
/// </remarks>
public sealed partial class TelegramUpdatesReceiver : IDisposable
{
    private readonly TelegramBotClient _bot;
    private readonly ITelegramRequestHandler _handler;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<TelegramUpdatesReceiver> _logger;
    private readonly Lock _sync = new();
    private bool _isStarted;
    private bool _isStopped;
    private CancellationTokenRegistration _stoppingRegistration;

    public TelegramUpdatesReceiver(
        TelegramBotClient bot,
        ITelegramRequestHandler handler,
        IHostApplicationLifetime lifetime,
        ILogger<TelegramUpdatesReceiver> logger)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(lifetime);
        ArgumentNullException.ThrowIfNull(logger);
        _bot = bot;
        _handler = handler;
        _lifetime = lifetime;
        _logger = logger;
    }

    public void Dispose()
    {
        _stoppingRegistration.Dispose();
        Stop();
    }

    /// <summary>
    ///     Включает приём апдейтов. Повторный вызов ничего не делает.
    /// </summary>
    public void Start()
    {
        lock (_sync)
        {
            if (_isStarted)
            {
                return;
            }

            _isStarted = true;
            // Обработчик ошибок - первым: подписка на апдейты сразу запускает цикл приёма,
            // и ошибка первого же getUpdates без него ушла бы в Trace
            _bot.OnError += _handler.OnErrorAsync;
            _bot.OnUpdate += OnUpdateAsync;
        }

        Log.ReceivingStarted(_logger);
        // Если приложение уже останавливается, колбэк выполнится прямо здесь
        _stoppingRegistration = _lifetime.ApplicationStopping.Register(static state => ((TelegramUpdatesReceiver) state!).Stop(), this);
    }

    /// <summary>
    ///     Выключает приём апдейтов. Повторный вызов ничего не делает.
    /// </summary>
    public void Stop()
    {
        lock (_sync)
        {
            if (!_isStarted || _isStopped)
            {
                return;
            }

            _isStopped = true;
            _bot.OnUpdate -= OnUpdateAsync;
            _bot.OnError -= _handler.OnErrorAsync;
        }

        Log.ReceivingStopped(_logger);
    }

    /// <summary>
    ///     Передаёт апдейт обработчику так же, как Telegram.Bot разводит его по своим событиям:
    ///     сообщение (новое, правка, пост канала, бизнес-сообщение) - в
    ///     <see cref="ITelegramRequestHandler.OnMessageAsync" /> с видом апдейта, остальное - в
    ///     <see cref="ITelegramRequestHandler.OnUpdateAsync" />.
    /// </summary>
    public static Task DispatchUpdateAsync(ITelegramRequestHandler handler, Update update)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(update);
        return update switch
        {
            { Message: { } message } => handler.OnMessageAsync(message, UpdateType.Message),
            { EditedMessage: { } message } => handler.OnMessageAsync(message, UpdateType.EditedMessage),
            { ChannelPost: { } message } => handler.OnMessageAsync(message, UpdateType.ChannelPost),
            { EditedChannelPost: { } message } => handler.OnMessageAsync(message, UpdateType.EditedChannelPost),
            { BusinessMessage: { } message } => handler.OnMessageAsync(message, UpdateType.BusinessMessage),
            { EditedBusinessMessage: { } message } => handler.OnMessageAsync(message, UpdateType.EditedBusinessMessage),
            _ => handler.OnUpdateAsync(update)
        };
    }

    private Task OnUpdateAsync(Update update)
    {
        return DispatchUpdateAsync(_handler, update);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Started receiving Telegram updates")]
        public static partial void ReceivingStarted(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Stopped receiving Telegram updates")]
        public static partial void ReceivingStopped(ILogger logger);
    }
}

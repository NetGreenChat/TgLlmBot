using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Llm;

namespace TgLlmBot.Services.DataAccess.TelegramMessages;

public interface ITelegramMessageStorage
{
    /// <summary>
    ///     Сохраняет сообщение вместе с метаданными его вложений (в состоянии
    ///     <see cref="DbMediaRecognitionStatus.Pending" /> - распознавание идёт отдельно и позже).
    /// </summary>
    /// <remarks>
    ///     Сообщение помечается как написанное без дополнительных просьб к системному промпту:
    ///     это верно и для сообщений пользователей, и для служебных ответов команд.
    ///     Повторно пришедшее или отредактированное сообщение обновляет уже сохранённую строку
    ///     (см. <see cref="StoreMessageAsync(Message, User, AppliedCustomPrompt, CancellationToken)" />).
    /// </remarks>
    /// <returns>Сохранённая строка истории.</returns>
    Task<DbChatMessage> StoreMessageAsync(
        Message message,
        User self,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Сохраняет ответ бота вместе с пометкой о том, под какой дополнительной просьбой
    ///     к системному промпту он был сгенерирован.
    /// </summary>
    /// <remarks>
    ///     Пометка нужна, чтобы разовая стилевая просьба одного пользователя не растекалась через
    ///     историю чата на ответы остальным: читая историю, модель по ней отличает свои ответы
    ///     под чужой просьбой от ответов в обычном стиле.
    ///     Сообщение чата - одна строка истории: если строка с таким <see cref="DbChatMessage.MessageId" />
    ///     уже есть (правка сообщения или повторная доставка апдейта), она обновляется - текст,
    ///     подпись, цитата и дата правки. Вложения пересоздаются, только если набор файлов
    ///     изменился, иначе готовые описания сохраняются; у вложений без файла (геопозиция,
    ///     опрос, чек-лист) обновляется описание - в нём всё их содержимое (см.
    ///     <see cref="StoredMessageUpdate.Apply" />). Эфемерные сообщения (у них
    ///     <see cref="DbChatMessage.MessageId" /> всегда 0) всегда добавляются новой строкой.
    /// </remarks>
    /// <returns>Сохранённая строка истории.</returns>
    Task<DbChatMessage> StoreMessageAsync(
        Message message,
        User self,
        AppliedCustomPrompt customPrompt,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Возвращает историю чата до указанного сообщения, исключая само сообщение, - окно, чьё
    ///     начало не сдвигается с каждым новым сообщением (см. <see cref="ChatHistoryWindow" />).
    /// </summary>
    Task<DbChatMessage[]> SelectContextMessagesAsync(
        Message message,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Возвращает историю чата до сообщения с указанными идентификатором и датой, исключая само
    ///     сообщение, - окно по тем же правилам, но со своим началом (см. <see cref="ChatHistoryWindow" />).
    /// </summary>
    /// <remarks>
    ///     Используется медиа-пайплайном при описании вложений: описание должно учитывать
    ///     контекст чата, который сложился до появления вложения.
    /// </remarks>
    Task<DbChatMessage[]> SelectContextMessagesBeforeAsync(
        long chatId,
        int messageId,
        DateTime date,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Сообщения ветки реплаев <paramref name="threadId" /> (сам корень ветки и все ответы в ней),
    ///     отправленные раньше <paramref name="beforeMessageId" />: не больше <paramref name="limit" />
    ///     самых свежих, в хронологическом порядке.
    /// </summary>
    /// <remarks>
    ///     Ветка - это цепочка реплаев друг на друга: Telegram помечает все её сообщения
    ///     общим <see cref="DbChatMessage.MessageThreadId" />. Длинная ветка выходит за окно
    ///     истории, и без её начала модель теряет нить разговора.
    /// </remarks>
    Task<DbChatMessage[]> SelectThreadMessagesAsync(
        long chatId,
        int threadId,
        int beforeMessageId,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Возвращает одно сообщение чата по его идентификатору.
    /// </summary>
    Task<DbChatMessage?> SelectMessageAsync(
        long chatId,
        int messageId,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Строка истории по её собственному идентификатору - единственный надёжный способ найти
    ///     эфемерное сообщение (у всех них <see cref="DbChatMessage.MessageId" /> равен 0).
    /// </summary>
    Task<DbChatMessage?> SelectMessageByIdAsync(
        Guid id,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Возвращает сообщения чата по их идентификаторам вместе с вложениями, в хронологическом
    ///     порядке. Чего в базе нет, того в результате не будет; сообщения выгнанных участников
    ///     не возвращаются, как и в выборке истории.
    /// </summary>
    /// <remarks>
    ///     Нужен ради цитат в строках реплаев: реплай из истории может указывать на сообщение,
    ///     которое в окно истории уже не попало, а модели важно видеть, на что отвечали.
    /// </remarks>
    Task<DbChatMessage[]> SelectMessagesAsync(
        long chatId,
        IReadOnlyCollection<int> messageIds,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Возвращает все части альбома в порядке их отправки.
    /// </summary>
    Task<DbChatMessage[]> SelectMediaGroupMessagesAsync(
        long chatId,
        string mediaGroupId,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Возвращает сообщения разрешённых чатов, вложения которых так и не доехали до конца
    ///     обработки (<see cref="DbMediaRecognitionStatus.Pending" />): не больше фиксированного
    ///     числа самых свежих.
    /// </summary>
    /// <remarks>
    ///     Очередь распознавания живёт только в памяти, поэтому всё, что стояло в ней на момент
    ///     остановки или было отброшено переполнением, иначе висело бы недоделанным навсегда -
    ///     подчистка ставит такие вложения в очередь заново.
    /// </remarks>
    /// <param name="chatIds">
    ///     Чаты, которые бот обслуживает. Хвосты чатов, убранных из списка, подчистка не трогает:
    ///     иначе они вечно занимали бы окно выборки.
    /// </param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    Task<DbChatMessage[]> SelectMessagesWithUnfinishedMediaAsync(
        IReadOnlyCollection<long> chatIds,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Отмечает, что вложение снова берутся описывать, и возвращает номер попытки.
    /// </summary>
    /// <remarks>
    ///     Вызывается до начала работы с файлом: если обработка уронит процесс, счётчик уже
    ///     записан, и после рестарта вложение не будет перезапускаться бесконечно.
    /// </remarks>
    Task<int> RegisterMediaAttemptAsync(
        Guid mediaId,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Сохраняет результаты обработки вложений: сжатое описание и состояние.
    /// </summary>
    Task UpdateMediaAsync(
        DbChatMessageMedia[] media,
        CancellationToken cancellationToken);
}

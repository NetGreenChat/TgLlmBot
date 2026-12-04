using System.Collections.Generic;
using System.Threading.Channels;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Пул per-chat очередей описания вложений - по одной очереди на каждый разрешённый чат.
///     Внутри чата задания обрабатываются строго последовательно, разные чаты - параллельно.
/// </summary>
/// <remarks>
///     Очередь нужна только ради истории чата: описания должны появляться и у вложений сообщений,
///     на которые бот не отвечал, иначе спросить про присланный полчаса назад мем будет не о чем.
/// </remarks>
public interface IMediaRecognitionQueues
{
    /// <summary>
    ///     Читатели очередей, сгруппированные по идентификатору чата.
    /// </summary>
    IReadOnlyDictionary<long, ChannelReader<MediaRecognitionJob>> Readers { get; }

    /// <summary>
    ///     Помещает задание в очередь чата, к которому оно относится. Никогда не ждёт места в очереди.
    /// </summary>
    /// <returns>
    ///     <see langword="true" />, если задание встало в очередь и будет обработано;
    ///     <see langword="false" />, если для чата нет очереди, очередь завершена или заполнена.
    ///     Не поставленное задание никуда не девается молча: вложение остаётся в базе недоделанным
    ///     (<see cref="TgLlmBot.DataAccess.Models.DbMediaRecognitionStatus.Pending" />), и его подберёт
    ///     следующий проход подчистки.
    /// </returns>
    bool TryEnqueue(long chatId, MediaRecognitionJob job);

    /// <summary>
    ///     Завершает все очереди - новые задания больше не принимаются. При остановке процесса
    ///     поставленные задания не дочитываются: их вложения остаются
    ///     <see cref="TgLlmBot.DataAccess.Models.DbMediaRecognitionStatus.Pending" />, и после перезапуска
    ///     их подбирает подчистка.
    /// </summary>
    void Complete();
}

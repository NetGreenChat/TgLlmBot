using System;

namespace TgLlmBot.BackgroundServices;

public class MediaRecognitionBackgroundServiceOptions
{
    public MediaRecognitionBackgroundServiceOptions(TimeSpan sweepInterval, string botName, int maxAttempts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sweepInterval, TimeSpan.Zero);
        ArgumentException.ThrowIfNullOrWhiteSpace(botName);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
        SweepInterval = sweepInterval;
        BotName = botName;
        MaxAttempts = maxAttempts;
    }

    /// <summary>
    ///     Как часто искать вложения, застрявшие на полпути. Это же - пауза между попытками
    ///     описать вложение после временного сбоя: повторяет его следующий проход подчистки.
    /// </summary>
    public TimeSpan SweepInterval { get; }

    /// <summary>
    ///     Имя бота - им подписаны его сообщения в истории, которую видит описатель вложений.
    /// </summary>
    public string BotName { get; }

    /// <summary>
    ///     Сколько раз браться за одно вложение. Попытка засчитывается до начала работы с файлом,
    ///     поэтому даже вложение, которое роняет процесс целиком, после рестартов перестанет
    ///     обрабатываться, а не будет ронять его по кругу.
    /// </summary>
    public int MaxAttempts { get; }
}

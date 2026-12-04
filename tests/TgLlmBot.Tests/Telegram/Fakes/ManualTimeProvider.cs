namespace TgLlmBot.Tests.Telegram.Fakes;

/// <summary>
///     Время, которое идёт только по команде теста: таймеры срабатывают, когда тест вызывает <see cref="Tick" />.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly Lock _sync = new();
    private readonly List<ManualTimer> _timers = [];

    /// <summary>
    ///     Сколько таймеров ещё не освобождено.
    /// </summary>
    public int ActiveTimers
    {
        get
        {
            lock (_sync)
            {
                return _timers.Count;
            }
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        lock (_sync)
        {
            _timers.Add(timer);
        }

        return timer;
    }

    /// <summary>
    ///     Срабатывают все живые таймеры - как будто прошёл их период.
    /// </summary>
    public void Tick()
    {
        ManualTimer[] timers;
        lock (_sync)
        {
            timers = _timers.ToArray();
        }

        foreach (var timer in timers)
        {
            timer.Fire();
        }
    }

    private void Remove(ManualTimer timer)
    {
        lock (_sync)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private int _isDisposed;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            return Volatile.Read(ref _isDisposed) == 0;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
            {
                owner.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        public void Fire()
        {
            if (Volatile.Read(ref _isDisposed) == 0)
            {
                callback(state);
            }
        }
    }
}

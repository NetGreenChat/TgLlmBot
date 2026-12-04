using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class DefaultMediaGroupTrackerTests
{
    [Fact]
    public async Task WaitForSettleAsync_IsNotStretchedByWallClockSteppingBack()
    {
        var time = new SteppingWallClock();
        var tracker = new DefaultMediaGroupTracker(time, NullLogger<DefaultMediaGroupTracker>.Instance);
        tracker.Register(1, "album");
        // NTP шагнул назад на час между приходом части и ожиданием (Raspberry Pi без RTC)
        time.WallClockOffset = TimeSpan.FromHours(-1);

        var wait = tracker.WaitForSettleAsync(1, "album", TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromMilliseconds(900));

        // По настенным часам ожидание растянулось бы на час, и воркер чата всё это время стоял бы
        await wait.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task WaitForSettleAsync_IsNotCutShortByWallClockSteppingForward()
    {
        var time = new SteppingWallClock();
        var tracker = new DefaultMediaGroupTracker(time, NullLogger<DefaultMediaGroupTracker>.Instance);
        tracker.Register(1, "album");
        time.WallClockOffset = TimeSpan.FromHours(2);

        var wait = tracker.WaitForSettleAsync(1, "album", TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        // По настенным часам альбом сразу считался бы собранным, хотя тишины не было ни секунды
        Assert.False(wait.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(900));
        await wait.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task WaitForSettleAsync_WaitsForSilenceAfterLastPart()
    {
        var time = new SteppingWallClock();
        var tracker = new DefaultMediaGroupTracker(time, NullLogger<DefaultMediaGroupTracker>.Instance);
        tracker.Register(1, "album");

        var wait = tracker.WaitForSettleAsync(1, "album", TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromMilliseconds(500));
        tracker.Register(1, "album");
        time.Advance(TimeSpan.FromMilliseconds(500));
        await Task.Delay(100, TestContext.Current.CancellationToken);

        // С последней части прошло 500 мс из 800 - альбом ещё едет
        Assert.False(wait.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(400));
        await wait.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task WaitForSettleAsync_StopsWaitingOnceAlbumIsFull()
    {
        var time = new SteppingWallClock();
        var tracker = new DefaultMediaGroupTracker(time, NullLogger<DefaultMediaGroupTracker>.Instance);
        tracker.Register(1, "album");

        var wait = tracker.WaitForSettleAsync(1, "album", TestContext.Current.CancellationToken);
        // Больше десяти частей Telegram в альбом не кладёт: на десятой досиживать тишину незачем
        for (var i = 0; i < 9; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(100));
            tracker.Register(1, "album");
        }

        await wait.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     Часы, у которых настенное время шагает само по себе, а монотонное и таймеры идут ровно.
    /// </summary>
    private sealed class SteppingWallClock : TimeProvider
    {
        private readonly FakeTimeProvider _inner = new(new DateTimeOffset(2026, 1, 1, 1, 0, 0, TimeSpan.Zero));

        public TimeSpan WallClockOffset { get; set; }

        public override long TimestampFrequency => _inner.TimestampFrequency;

        public void Advance(TimeSpan delta)
        {
            _inner.Advance(delta);
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _inner.GetUtcNow() + WallClockOffset;
        }

        public override long GetTimestamp()
        {
            return _inner.GetTimestamp();
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            return _inner.CreateTimer(callback, state, dueTime, period);
        }
    }
}

using System;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Кадры, вырезанные из анимации, вместе с таймингом исходника.
/// </summary>
/// <remarks>
///     Из кадров собирается видеофайл (<see cref="MjpegAviWriter" />), и тайминг нужен не для
///     красоты: частота кадров видео - это число кадров, делённое на длительность исходной
///     анимации, и без неё модель не поймёт, кадры сняты за секунду или за минуту.
/// </remarks>
public sealed class RenderedAnimation
{
    public RenderedAnimation(
        byte[][] frames,
        int frameWidth,
        int frameHeight,
        double sourceFps,
        int[] sourceFrameIndices,
        int sourceFrameCount,
        TimeSpan sourceDuration)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(sourceFrameIndices);
        ArgumentOutOfRangeException.ThrowIfZero(frames.Length);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceFps);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sourceDuration, TimeSpan.Zero);
        // Индекс на каждый кадр, и кадров в исходнике не меньше, чем вырезано
        if (sourceFrameIndices.Length != frames.Length)
        {
            throw new ArgumentException("Frame indices count must match frames count.", nameof(sourceFrameIndices));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(sourceFrameCount, frames.Length);
        Frames = frames;
        FrameWidth = frameWidth;
        FrameHeight = frameHeight;
        SourceFps = sourceFps;
        SourceFrameIndices = sourceFrameIndices;
        SourceFrameCount = sourceFrameCount;
        SourceDuration = sourceDuration;
    }

    /// <summary>
    ///     Кадры в JPEG в порядке воспроизведения, равномерно по всей длине анимации.
    /// </summary>
    public byte[][] Frames { get; }

    /// <summary>
    ///     Ширина кадра в пикселях.
    /// </summary>
    public int FrameWidth { get; }

    /// <summary>
    ///     Высота кадра в пикселях.
    /// </summary>
    public int FrameHeight { get; }

    /// <summary>
    ///     Частота кадров исходной анимации.
    /// </summary>
    public double SourceFps { get; }

    /// <summary>
    ///     Номера вырезанных кадров в исходной анимации.
    /// </summary>
    public int[] SourceFrameIndices { get; }

    /// <summary>
    ///     Сколько кадров было в исходной анимации целиком.
    /// </summary>
    public int SourceFrameCount { get; }

    /// <summary>
    ///     Длительность исходной анимации - она же длительность собранного из кадров видео.
    /// </summary>
    public TimeSpan SourceDuration { get; }
}

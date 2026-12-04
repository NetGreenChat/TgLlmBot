using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using SkiaSharp.Skottie;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Рисует кадры анимированного стикера через Skottie - Lottie-движок Skia.
/// </summary>
/// <remarks>
///     <para>
///         Всё считается на CPU внутри процесса: ни ffmpeg, ни другого внешнего рендерера не нужно,
///         а Raspberry Pi отрисовка десятка векторных кадров стоит порядка сотни миллисекунд.
///         Дороже она и не бывает: описания стикеров кэшируются, поэтому один и тот же стикер
///         рисуется в чате один раз.
///     </para>
///     <para>
///         Skottie - нативный код, и вредная анимация способна уронить или повесить в нём весь
///         процесс. Поэтому до Skottie анимация проходит проверку
///         (<see cref="LottieAnimationValidator" />), а сама отрисовка идёт в отдельном потоке
///         с большим стеком и с бюджетом времени: не уложилась - кадры не ждём, вложение уйдёт
///         в модель превью. Одновременных отрисовок не больше <see cref="MaxConcurrentRenders" />
///         на весь процесс: даже если что-то проскочит проверку и зависнет, оно займёт свой слот,
///         а не все ядра.
///     </para>
/// </remarks>
public partial class DefaultAnimatedStickerRenderer : IAnimatedStickerRenderer
{
    /// <summary>
    ///     Сколько кадров вырезаем из анимации.
    /// </summary>
    /// <remarks>
    ///     Стикер - это трёхсекундная петля, и шестнадцати кадров хватает, чтобы модель увидела
    ///     не только позу, но и само движение: появившуюся надпись, смену выражения лица, жест.
    /// </remarks>
    private const int MaxFrames = 16;

    /// <summary>
    ///     Сторона кадра в пикселях.
    /// </summary>
    /// <remarks>
    ///     Стикеры Telegram нарисованы в 512x512, но кадры видео модель всё равно сжимает
    ///     под свой потолок в 70 soft-токенов - это примерно 384 пикселя по стороне. Рисовать
    ///     крупнее незачем: и Pi, и сеть заплатят, а модель разницы не увидит.
    /// </remarks>
    private const int FrameSize = 384;

    private const int JpegQuality = 82;

    /// <summary>
    ///     Предохранитель от gzip-бомбы: у Telegram TGS не больше 64 КБ, что разворачивается
    ///     в единицы мегабайт JSON.
    /// </summary>
    private const int MaxLottieJsonBytes = 8 * 1024 * 1024;

    /// <summary>
    ///     Подстановка на случай, если в анимации не указана частота кадров. Она же - самая
    ///     высокая частота, которую Telegram допускает у стикеров.
    /// </summary>
    private const double FallbackFps = 60;

    /// <summary>
    ///     Стек потока отрисовки. Глубину вложенности ограничивает проверка, а запас по стеку -
    ///     вторая линия обороны: нативное переполнение стека не перехватывается и роняет процесс.
    /// </summary>
    private const int RenderThreadStackSize = 16 * 1024 * 1024;

    /// <summary>
    ///     Сколько стикеров рисуется одновременно на весь процесс.
    /// </summary>
    private const int MaxConcurrentRenders = 2;

    /// <summary>
    ///     Потолок длительности видео, собранного из кадров.
    /// </summary>
    /// <remarks>
    ///     Петля стикера Telegram не длиннее трёх секунд, но длительность в TGS ничем не проверяется,
    ///     а видео "на сутки" из шестнадцати кадров сервер модели раскладывал бы по меткам времени.
    /// </remarks>
    private static readonly TimeSpan MaxVideoDuration = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     Слоты отрисовки - общие для всего процесса, как и сам нативный движок. Слот освобождает
    ///     поток отрисовки, когда действительно закончит, а не тот, кто перестал его ждать.
    /// </summary>
    private static readonly SemaphoreSlim RenderSlots = new(MaxConcurrentRenders, MaxConcurrentRenders);

    private readonly ILogger<DefaultAnimatedStickerRenderer> _logger;
    private readonly DefaultAnimatedStickerRendererOptions _options;
    private readonly TimeProvider _timeProvider;

    public DefaultAnimatedStickerRenderer(
        DefaultAnimatedStickerRendererOptions options,
        TimeProvider timeProvider,
        ILogger<DefaultAnimatedStickerRenderer> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<MediaOperationResult<RenderedAnimation>> RenderAsync(byte[] content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        cancellationToken.ThrowIfCancellationRequested();
        if (content.Length is 0)
        {
            return MediaOperationResult<RenderedAnimation>.PermanentFailure();
        }

        var json = Decompress(content);
        if (json is null)
        {
            return MediaOperationResult<RenderedAnimation>.PermanentFailure();
        }

        var validation = LottieAnimationValidator.Validate(json);
        if (validation is not LottieValidationError.None)
        {
            Log.AnimationRejected(_logger, content.Length, json.Length, validation);
            return MediaOperationResult<RenderedAnimation>.PermanentFailure();
        }

        var startedAt = _timeProvider.GetTimestamp();
        if (!await RenderSlots.WaitAsync(_options.RenderTimeout, cancellationToken))
        {
            // Все слоты заняты дольше бюджета: дело не в этом стикере - попробовать стоит позже
            Log.RenderSlotsBusy(_logger, content.Length, MaxConcurrentRenders);
            return MediaOperationResult<RenderedAnimation>.TransientFailure();
        }

        var job = new RenderJob(json, content.Length, startedAt, _options.RenderTimeout, _timeProvider, _logger);
        var started = false;
        try
        {
            var thread = new Thread(job.Run, RenderThreadStackSize)
            {
                IsBackground = true,
                Name = "TGS renderer"
            };
            thread.Start();
            started = true;
        }
        finally
        {
            if (!started)
            {
                RenderSlots.Release();
            }
        }

        var remaining = _options.RenderTimeout - _timeProvider.GetElapsedTime(startedAt);
        try
        {
            return await job.Completion.WaitAsync(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, _timeProvider, cancellationToken);
        }
        catch (TimeoutException)
        {
            // Нативный вызов не прервать: поток доработает сам, а остальные кадры, увидев
            // брошенное задание, рисовать уже не станет
            job.Abandon();
            Log.RenderTimedOut(_logger, content.Length, (long) _options.RenderTimeout.TotalMilliseconds);
            return MediaOperationResult<RenderedAnimation>.PermanentFailure();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            job.Abandon();
            throw;
        }
    }

    /// <summary>
    ///     Разворачивает gzip с ограничением на размер результата.
    /// </summary>
    [SuppressMessage("Style", "IDE0063:Use simple \'using\' statement")]
    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    private byte[]? Decompress(byte[] content)
    {
        try
        {
            using (var source = new MemoryStream(content, false))
            {
                using (var gzip = new GZipStream(source, CompressionMode.Decompress))
                {
                    // Больше потолка буфер всё равно не понадобится: на нём распаковка и обрывается
                    using (var target = new MemoryStream(Math.Min(content.Length * 4, MaxLottieJsonBytes)))
                    {
                        var buffer = new byte[81920];
                        int read;
                        while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (target.Length + read > MaxLottieJsonBytes)
                            {
                                Log.AnimationTooLarge(_logger, content.Length, MaxLottieJsonBytes);
                                return null;
                            }

                            target.Write(buffer, 0, read);
                        }

                        return target.ToArray();
                    }
                }
            }
        }
        catch (InvalidDataException ex)
        {
            Log.AnimationNotUnpacked(_logger, content.Length, ex);
            return null;
        }
    }

    /// <summary>
    ///     Длительность видео - длительность исходной анимации; если её нет или она не похожа на
    ///     правду, она считается по числу кадров и частоте. В любом случае на кадр приходится не
    ///     меньше кадра при 60 fps, а всё видео не длиннее <see cref="MaxVideoDuration" />.
    /// </summary>
    private static TimeSpan SelectDuration(TimeSpan declared, int sourceFrameCount, double fps, int frameCount)
    {
        var seconds = declared.TotalSeconds;
        if (!double.IsFinite(seconds) || seconds <= 0)
        {
            seconds = sourceFrameCount / fps;
        }

        var minimum = frameCount / FallbackFps;
        return TimeSpan.FromSeconds(Math.Clamp(seconds, minimum, Math.Max(minimum, MaxVideoDuration.TotalSeconds)));
    }

    /// <summary>
    ///     Одна отрисовка в собственном потоке.
    /// </summary>
    private sealed class RenderJob
    {
        private readonly TimeSpan _budget;
        private readonly TaskCompletionSource<MediaOperationResult<RenderedAnimation>> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly int _contentLength;
        private readonly byte[] _json;
        private readonly ILogger _logger;
        private readonly long _startedAt;
        private readonly TimeProvider _timeProvider;
        private volatile bool _abandoned;

        public RenderJob(
            byte[] json,
            int contentLength,
            long startedAt,
            TimeSpan budget,
            TimeProvider timeProvider,
            ILogger logger)
        {
            _json = json;
            _contentLength = contentLength;
            _startedAt = startedAt;
            _budget = budget;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        public Task<MediaOperationResult<RenderedAnimation>> Completion => _completion.Task;

        private bool MustStop => _abandoned || _timeProvider.GetElapsedTime(_startedAt) > _budget;

        /// <summary>
        ///     Ждать результата больше некому: оставшиеся кадры рисовать незачем.
        /// </summary>
        public void Abandon()
        {
            _abandoned = true;
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
        public void Run()
        {
            try
            {
                _completion.TrySetResult(Render());
            }
            catch (Exception ex)
            {
                // Сюда же приезжает отсутствующая нативная библиотека Skia. Из собственного потока
                // не должно вылететь ничего: необработанное исключение в нём роняет процесс
                Log.RenderFailed(_logger, _contentLength, ex);
                _completion.TrySetResult(MediaOperationResult<RenderedAnimation>.PermanentFailure());
            }
            finally
            {
                RenderSlots.Release();
                if (_abandoned)
                {
                    Log.AbandonedRenderFinished(_logger, _contentLength, (long) _timeProvider.GetElapsedTime(_startedAt).TotalMilliseconds);
                }
            }
        }

        [SuppressMessage("Style", "IDE0063:Use simple \'using\' statement")]
        [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
        private MediaOperationResult<RenderedAnimation> Render()
        {
            using (var data = SKData.CreateCopy(_json))
            {
                // Skottie молча возвращает false и на не-Lottie JSON, и на битой анимации
                if (!Animation.TryCreate(data, out var animation))
                {
                    Log.AnimationNotParsed(_logger, _contentLength, _json.Length);
                    return MediaOperationResult<RenderedAnimation>.PermanentFailure();
                }

                using (animation)
                {
                    return RenderFrames(animation);
                }
            }
        }

        [SuppressMessage("Style", "IDE0063:Use simple \'using\' statement")]
        [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
        private MediaOperationResult<RenderedAnimation> RenderFrames(Animation animation)
        {
            var span = animation.OutPoint - animation.InPoint;
            var sourceFrameCount = double.IsFinite(span) && span >= 1
                ? (int) Math.Min(Math.Round(span), int.MaxValue)
                : 1;
            var frameCount = Math.Min(MaxFrames, sourceFrameCount);
            var fps = double.IsFinite(animation.Fps) && animation.Fps > 0 ? animation.Fps : FallbackFps;
            var imageInfo = new SKImageInfo(FrameSize, FrameSize, SKColorType.Rgba8888, SKAlphaType.Premul);
            using (var surface = SKSurface.Create(imageInfo))
            {
                var canvas = surface.Canvas;
                var destination = new SKRect(0, 0, FrameSize, FrameSize);
                var frames = new byte[frameCount][];
                var frameIndices = new int[frameCount];
                for (var i = 0; i < frameCount; i++)
                {
                    if (MustStop)
                    {
                        Log.RenderStopped(_logger, _contentLength, i, frameCount, (long) _timeProvider.GetElapsedTime(_startedAt).TotalMilliseconds);
                        return MediaOperationResult<RenderedAnimation>.PermanentFailure();
                    }

                    // Кадры берём равномерно по всей длине петли, включая самый первый и самый последний
                    var frameIndex = frameCount is 1
                        ? 0
                        : (int) Math.Round((double) i * (sourceFrameCount - 1) / (frameCount - 1));
                    frameIndices[i] = frameIndex;

                    // Прозрачность JPEG не переживёт, поэтому кадр кладётся на белое: на нём
                    // различимы и тёмные контуры, и светлая заливка
                    canvas.Clear(SKColors.White);
                    // Номер кадра Skottie отсчитывает от начала анимации, а не от нуля таймлайна:
                    // InPoint она прибавляет сама, и прибавлять его ещё раз - значит промотать
                    // анимацию на её же начало и упереться в OutPoint на хвосте
                    animation.SeekFrame(frameIndex);
                    animation.Render(canvas, destination);
                    using (var image = surface.Snapshot())
                    {
                        using (var encoded = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality))
                        {
                            frames[i] = encoded.ToArray();
                        }
                    }
                }

                var duration = SelectDuration(animation.Duration, sourceFrameCount, fps, frameCount);
                var elapsedMilliseconds = (long) _timeProvider.GetElapsedTime(_startedAt).TotalMilliseconds;
                Log.AnimationRendered(
                    _logger,
                    _contentLength,
                    frameCount,
                    sourceFrameCount,
                    elapsedMilliseconds);
                return MediaOperationResult<RenderedAnimation>.Success(new(
                    frames,
                    FrameSize,
                    FrameSize,
                    fps,
                    frameIndices,
                    sourceFrameCount,
                    duration));
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Rendered {FrameCount} of {SourceFrameCount} frame(s) from an animated sticker of {ContentLength} bytes in {ElapsedMilliseconds} ms")]
        public static partial void AnimationRendered(ILogger logger, int contentLength, int frameCount, int sourceFrameCount, long elapsedMilliseconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Animated sticker of {ContentLength} bytes ({JsonLength} bytes of JSON) was rejected before rendering: {Reason}")]
        public static partial void AnimationRejected(ILogger logger, int contentLength, int jsonLength, LottieValidationError reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Skottie could not parse an animated sticker of {ContentLength} bytes ({JsonLength} bytes of JSON)")]
        public static partial void AnimationNotParsed(ILogger logger, int contentLength, int jsonLength);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Animated sticker of {ContentLength} bytes unpacks into more than {MaxJsonLength} bytes of JSON")]
        public static partial void AnimationTooLarge(ILogger logger, int contentLength, int maxJsonLength);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Animated sticker of {ContentLength} bytes is not a valid gzip stream")]
        public static partial void AnimationNotUnpacked(ILogger logger, int contentLength, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "All {MaxConcurrentRenders} animated sticker render slots stayed busy, sticker of {ContentLength} bytes is not rendered")]
        public static partial void RenderSlotsBusy(ILogger logger, int contentLength, int maxConcurrentRenders);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Animated sticker of {ContentLength} bytes did not render within {RenderTimeoutMilliseconds} ms")]
        public static partial void RenderTimedOut(ILogger logger, int contentLength, long renderTimeoutMilliseconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Stopped rendering an animated sticker of {ContentLength} bytes at frame {FrameNumber} of {FrameCount} after {ElapsedMilliseconds} ms")]
        public static partial void RenderStopped(ILogger logger, int contentLength, int frameNumber, int frameCount, long elapsedMilliseconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Abandoned render of an animated sticker of {ContentLength} bytes finished after {ElapsedMilliseconds} ms")]
        public static partial void AbandonedRenderFinished(ILogger logger, int contentLength, long elapsedMilliseconds);

        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to render an animated sticker of {ContentLength} bytes")]
        public static partial void RenderFailed(ILogger logger, int contentLength, Exception exception);
    }
}

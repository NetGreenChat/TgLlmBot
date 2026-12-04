using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Рисует кадры анимированного стикера через Skottie - Lottie-движок Skia - в дочернем процессе.
/// </summary>
/// <remarks>
///     <para>
///         Всё считается на CPU: ни ffmpeg, ни другого внешнего рендерера не нужно. Запуск
///         дочернего процесса вместе с отрисовкой восьми векторных кадров настоящего стикера
///         занимает на машине разработчика меньше 100 мс, на Raspberry Pi - в разы дольше, но
///         всё равно далеко от бюджета. И случается это редко: описания стикеров кэшируются,
///         поэтому один и тот же стикер рисуется в чате один раз.
///     </para>
///     <para>
///         Skottie - нативный код, и вредная анимация способна съесть в нём гигабайты памяти,
///         часами рисовать один кадр или уронить процесс. Поэтому до Skottie анимация проходит
///         проверку (<see cref="LottieAnimationValidator" />), а рисует её отдельный процесс
///         (<see cref="AnimatedStickerRenderWorker" />): вышел из бюджета времени или памяти -
///         убит, упал - бота это не касается, вложение уйдёт в модель превью. Одновременных
///         отрисовок не больше <see cref="MaxConcurrentRenders" /> на весь процесс бота.
///     </para>
/// </remarks>
public partial class DefaultAnimatedStickerRenderer : IAnimatedStickerRenderer
{
    /// <summary>
    ///     Сколько стикеров рисуется одновременно на весь процесс.
    /// </summary>
    private const int MaxConcurrentRenders = 2;

    /// <summary>
    ///     Сколько последних символов stderr дочернего процесса попадает в лог.
    /// </summary>
    private const int MaxErrorOutputChars = 4096;

    /// <summary>
    ///     Как часто проверять, не вышел ли дочерний процесс из бюджета.
    /// </summary>
    private static readonly TimeSpan WatchInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>
    ///     Сколько ждать, пока убитый дочерний процесс действительно завершится.
    /// </summary>
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     Слоты отрисовки - общие для всего процесса. Слот освобождается, когда дочерний процесс
    ///     действительно завершился - сам или убитым.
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

    /// <summary>
    ///     Чем кончилось наблюдение за дочерним процессом.
    /// </summary>
    private enum WorkerOutcome
    {
        Exited = 0,
        TimedOut = 1,
        OutOfMemory = 2,
        OutputTooLarge = 3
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

        try
        {
            return await RenderInWorkerAsync(json, content.Length, startedAt, cancellationToken);
        }
        finally
        {
            RenderSlots.Release();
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
                    using (var target = new MemoryStream(Math.Min(content.Length * 4, AnimatedStickerRenderWorker.MaxLottieJsonBytes)))
                    {
                        var buffer = new byte[81920];
                        int read;
                        while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (target.Length + read > AnimatedStickerRenderWorker.MaxLottieJsonBytes)
                            {
                                Log.AnimationTooLarge(_logger, content.Length, AnimatedStickerRenderWorker.MaxLottieJsonBytes);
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
    ///     Рисует анимацию в дочернем процессе и следит, чтобы тот не вышел из бюджета времени
    ///     и памяти. Из этого метода дочерний процесс живым не выходит.
    /// </summary>
    private async Task<MediaOperationResult<RenderedAnimation>> RenderInWorkerAsync(
        byte[] json,
        int contentLength,
        long startedAt,
        CancellationToken cancellationToken)
    {
        var startInfo = AnimatedStickerRenderWorker.CreateStartInfo();
        if (startInfo is null)
        {
            Log.WorkerNotFound(_logger, contentLength);
            return MediaOperationResult<RenderedAnimation>.PermanentFailure();
        }

        using var process = new Process();
        process.StartInfo = startInfo;
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            Log.WorkerNotStarted(_logger, contentLength, startInfo.FileName, ex);
            return MediaOperationResult<RenderedAnimation>.PermanentFailure();
        }

        try
        {
            var input = WriteInputAsync(process.StandardInput.BaseStream, json);
            var output = ReadOutputAsync(process.StandardOutput.BaseStream);
            var errors = ReadErrorsAsync(process.StandardError);
            var outcome = await WatchAsync(process, output, startedAt, cancellationToken);
            var elapsedMilliseconds = (long) _timeProvider.GetElapsedTime(startedAt).TotalMilliseconds;
            switch (outcome)
            {
                case WorkerOutcome.TimedOut:
                    Log.RenderTimedOut(_logger, contentLength, (long) _options.RenderTimeout.TotalMilliseconds);
                    return MediaOperationResult<RenderedAnimation>.PermanentFailure();
                case WorkerOutcome.OutOfMemory:
                    Log.RenderOutOfMemory(_logger, contentLength, _options.MemoryLimitBytes / (1024 * 1024), elapsedMilliseconds);
                    return MediaOperationResult<RenderedAnimation>.PermanentFailure();
                case WorkerOutcome.OutputTooLarge:
                    Log.WorkerOutputInvalid(_logger, contentLength);
                    return MediaOperationResult<RenderedAnimation>.PermanentFailure();
            }

            await input;
            var response = await output;
            var exitCode = process.ExitCode;
            switch (exitCode)
            {
                case AnimatedStickerRenderWorker.RenderedExitCode:
                    var animation = response is null ? null : AnimatedStickerRenderWorker.ReadResponse(response);
                    if (animation is null)
                    {
                        Log.WorkerOutputInvalid(_logger, contentLength);
                        return MediaOperationResult<RenderedAnimation>.PermanentFailure();
                    }

                    Log.AnimationRendered(_logger, contentLength, animation.Frames.Length, animation.SourceFrameCount, elapsedMilliseconds);
                    return MediaOperationResult<RenderedAnimation>.Success(animation);
                case AnimatedStickerRenderWorker.NotParsedExitCode:
                    Log.AnimationNotParsed(_logger, contentLength, json.Length);
                    return MediaOperationResult<RenderedAnimation>.PermanentFailure();
                case AnimatedStickerRenderWorker.BlankExitCode:
                    Log.AnimationBlank(_logger, contentLength);
                    return MediaOperationResult<RenderedAnimation>.PermanentFailure();
                default:
                    // Упал (в том числе нативно) или отказался по своим причинам: повтор дал бы то же
                    Log.WorkerFailed(_logger, contentLength, exitCode, await errors);
                    return MediaOperationResult<RenderedAnimation>.PermanentFailure();
            }
        }
        finally
        {
            await KillAsync(process);
        }
    }

    /// <summary>
    ///     Ждёт завершения дочернего процесса, пока тот укладывается в бюджет времени и памяти.
    /// </summary>
    private async Task<WorkerOutcome> WatchAsync(
        Process process,
        Task<byte[]?> output,
        long startedAt,
        CancellationToken cancellationToken)
    {
        var exited = process.WaitForExitAsync(cancellationToken);
        while (true)
        {
            var remaining = _options.RenderTimeout - _timeProvider.GetElapsedTime(startedAt);
            if (remaining <= TimeSpan.Zero)
            {
                return WorkerOutcome.TimedOut;
            }

            await Task.WhenAny(exited, Task.Delay(remaining < WatchInterval ? remaining : WatchInterval, _timeProvider, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            if (exited.IsCompleted)
            {
                return WorkerOutcome.Exited;
            }

            if (output.IsCompleted && await output is null)
            {
                return WorkerOutcome.OutputTooLarge;
            }

            if (GetWorkingSet(process) > _options.MemoryLimitBytes)
            {
                return WorkerOutcome.OutOfMemory;
            }
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private async Task KillAsync(Process process)
    {
        try
        {
            if (process.HasExited)
            {
                return;
            }

            process.Kill(true);
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(KillTimeout, _timeProvider, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Процесс успел завершиться сам или не убивается: больше с ним сделать нечего
            Log.WorkerNotKilled(_logger, ex);
        }
    }

    private static long GetWorkingSet(Process process)
    {
        try
        {
            process.Refresh();
            return process.WorkingSet64;
        }
        catch (InvalidOperationException)
        {
            // Процесс уже завершился
            return 0;
        }
    }

    /// <summary>
    ///     Отдаёт анимацию в stdin дочернего процесса и закрывает его - это знак, что вход кончился.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private static async Task WriteInputAsync(Stream input, byte[] json)
    {
        try
        {
            await using (input)
            {
                await input.WriteAsync(json);
            }
        }
        catch (Exception)
        {
            // Процесс завершился, не дочитав вход: что с ним случилось, скажет код завершения
        }
    }

    /// <summary>
    ///     Читает stdout дочернего процесса целиком, но не больше <see cref="AnimatedStickerRenderWorker.MaxResponseBytes" />.
    /// </summary>
    /// <returns>Ответ либо <see langword="null" />, если он оказался больше потолка или поток оборвался.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private static async Task<byte[]?> ReadOutputAsync(Stream output)
    {
        try
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await output.ReadAsync(chunk)) > 0)
            {
                if (buffer.Length + read > AnimatedStickerRenderWorker.MaxResponseBytes)
                {
                    return null;
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read));
            }

            return buffer.ToArray();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    ///     Читает stderr дочернего процесса, оставляя для лога только хвост.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private static async Task<string> ReadErrorsAsync(StreamReader errors)
    {
        var tail = new StringBuilder();
        try
        {
            var chunk = new char[4096];
            int read;
            while ((read = await errors.ReadAsync(chunk)) > 0)
            {
                tail.Append(chunk, 0, read);
                if (tail.Length > MaxErrorOutputChars)
                {
                    tail.Remove(0, tail.Length - MaxErrorOutputChars);
                }
            }
        }
        catch (Exception)
        {
            // Хвост, какой успели прочитать
        }

        return tail.ToString();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Rendered {FrameCount} of {SourceFrameCount} frame(s) from an animated sticker of {ContentLength} bytes in {ElapsedMilliseconds} ms")]
        public static partial void AnimationRendered(ILogger logger, int contentLength, int frameCount, int sourceFrameCount, long elapsedMilliseconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Animated sticker of {ContentLength} bytes ({JsonLength} bytes of JSON) was rejected before rendering: {Reason}")]
        public static partial void AnimationRejected(ILogger logger, int contentLength, int jsonLength, LottieValidationError reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Skottie could not parse an animated sticker of {ContentLength} bytes ({JsonLength} bytes of JSON)")]
        public static partial void AnimationNotParsed(ILogger logger, int contentLength, int jsonLength);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Animated sticker of {ContentLength} bytes drew nothing visible on any frame")]
        public static partial void AnimationBlank(ILogger logger, int contentLength);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Animated sticker of {ContentLength} bytes unpacks into more than {MaxJsonLength} bytes of JSON")]
        public static partial void AnimationTooLarge(ILogger logger, int contentLength, int maxJsonLength);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Animated sticker of {ContentLength} bytes is not a valid gzip stream")]
        public static partial void AnimationNotUnpacked(ILogger logger, int contentLength, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "All {MaxConcurrentRenders} animated sticker render slots stayed busy, sticker of {ContentLength} bytes is not rendered")]
        public static partial void RenderSlotsBusy(ILogger logger, int contentLength, int maxConcurrentRenders);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Animated sticker of {ContentLength} bytes did not render within {RenderTimeoutMilliseconds} ms, the render process is killed")]
        public static partial void RenderTimedOut(ILogger logger, int contentLength, long renderTimeoutMilliseconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Rendering an animated sticker of {ContentLength} bytes took more than {MemoryLimitMegabytes} MB in {ElapsedMilliseconds} ms, the render process is killed")]
        public static partial void RenderOutOfMemory(ILogger logger, int contentLength, long memoryLimitMegabytes, long elapsedMilliseconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Render process returned a malformed response for an animated sticker of {ContentLength} bytes")]
        public static partial void WorkerOutputInvalid(ILogger logger, int contentLength);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Render process failed with exit code {ExitCode} on an animated sticker of {ContentLength} bytes: {ErrorOutput}")]
        public static partial void WorkerFailed(ILogger logger, int contentLength, int exitCode, string errorOutput);

        [LoggerMessage(Level = LogLevel.Error, Message = "Cannot find how to start the render process, animated sticker of {ContentLength} bytes is not rendered")]
        public static partial void WorkerNotFound(ILogger logger, int contentLength);

        [LoggerMessage(Level = LogLevel.Error, Message = "Failed to start the render process {FileName}, animated sticker of {ContentLength} bytes is not rendered")]
        public static partial void WorkerNotStarted(ILogger logger, int contentLength, string fileName, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to kill the render process")]
        public static partial void WorkerNotKilled(ILogger logger, Exception exception);
    }
}

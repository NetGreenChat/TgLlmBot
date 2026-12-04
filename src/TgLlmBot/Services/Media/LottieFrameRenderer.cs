using System;
using System.Diagnostics.CodeAnalysis;
using SkiaSharp;
using SkiaSharp.Skottie;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Рисует кадры Lottie-анимации через Skottie - Lottie-движок Skia: равномерно по всей длине
///     петли, на ровном сером фоне, в JPEG.
/// </summary>
/// <remarks>
///     Сам по себе этот код вредной анимации не переживёт: Skottie - нативный код, который не
///     прервать и не ограничить по памяти. Поэтому его вызывает только дочерний процесс
///     отрисовки (<see cref="AnimatedStickerRenderWorker" />), а анимация до него проходит
///     проверку (<see cref="LottieAnimationValidator" />).
/// </remarks>
public static class LottieFrameRenderer
{
    /// <summary>
    ///     Сколько кадров вырезаем из анимации.
    /// </summary>
    /// <remarks>
    ///     Сервер модели сам прореживает видео примерно до двух кадров в секунду (но не меньше
    ///     четырёх кадров), а петля стикера Telegram не длиннее трёх секунд: модель смотрит
    ///     4–6 кадров, сколько бы их ни было нарисовано. Восьми хватает с запасом, чтобы она увидела
    ///     не только позу, но и само движение, а Raspberry Pi не рисует кадры, которых никто не увидит.
    /// </remarks>
    public const int MaxFrames = 8;

    /// <summary>
    ///     Сторона кадра в пикселях.
    /// </summary>
    /// <remarks>
    ///     Стикеры Telegram нарисованы в 512x512, но кадры видео модель всё равно сжимает
    ///     под свой потолок в 70 soft-токенов - это примерно 384 пикселя по стороне. Рисовать
    ///     крупнее незачем: и Pi, и сеть заплатят, а модель разницы не увидит.
    /// </remarks>
    public const int FrameSize = 384;

    private const int JpegQuality = 82;

    /// <summary>
    ///     Подстановка на случай, если в анимации не указана частота кадров. Она же - самая
    ///     высокая частота, которую Telegram допускает у стикеров.
    /// </summary>
    private const double FallbackFps = 60;

    /// <summary>
    ///     С какой непрозрачности пиксель считается нарисованным: еле заметный край сглаживания
    ///     рисунком не считается.
    /// </summary>
    private const byte VisibleAlpha = 16;

    /// <summary>
    ///     Потолок длительности видео, собранного из кадров.
    /// </summary>
    /// <remarks>
    ///     Петля стикера Telegram не длиннее трёх секунд, но длительность в TGS ничем не проверяется,
    ///     а видео "на сутки" из восьми кадров сервер модели раскладывал бы по меткам времени.
    /// </remarks>
    private static readonly TimeSpan MaxVideoDuration = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     Фон кадра - ровный средне-серый.
    /// </summary>
    /// <remarks>
    ///     Фон у стикера прозрачный, а JPEG прозрачности не знает. На белом пропадают белые
    ///     стикеры - а это почти половина анимаций Telegram: модель видела пустые кадры и честно
    ///     описывала "пустое белое пространство". На средне-сером видны и белые, и чёрные детали;
    ///     шахматная клетка на тех же стикерах путала модель чаще (пятна клетки в просветах белых
    ///     фигур она принимала за глаза и детали рисунка).
    /// </remarks>
    public static SKColor BackgroundColor { get; } = new(0x80, 0x80, 0x80);

    /// <summary>
    ///     Рисует кадры анимации.
    /// </summary>
    /// <param name="json">Lottie-JSON анимации, уже прошедший проверку.</param>
    /// <returns>Кадры в JPEG вместе с таймингом исходника либо причина, по которой их нет.</returns>
    [SuppressMessage("Style", "IDE0063:Use simple \'using\' statement")]
    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    public static LottieRenderResult Render(byte[] json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using (var data = SKData.CreateCopy(json))
        {
            // Skottie молча возвращает false и на не-Lottie JSON, и на битой анимации
            if (!Animation.TryCreate(data, out var animation))
            {
                return LottieRenderResult.NotParsed;
            }

            using (animation)
            {
                return RenderFrames(animation);
            }
        }
    }

    [SuppressMessage("Style", "IDE0063:Use simple \'using\' statement")]
    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    private static LottieRenderResult RenderFrames(Animation animation)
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
            var anythingDrawn = false;
            for (var i = 0; i < frameCount; i++)
            {
                // Кадры берём равномерно по всей длине петли, включая самый первый и самый последний
                var frameIndex = frameCount is 1
                    ? 0
                    : (int) Math.Round((double) i * (sourceFrameCount - 1) / (frameCount - 1));
                frameIndices[i] = frameIndex;

                // Сначала кадр рисуется на прозрачном - так видно, нарисовано ли хоть что-то
                canvas.Clear(SKColors.Transparent);
                // Номер кадра Skottie отсчитывает от начала анимации, а не от нуля таймлайна:
                // InPoint она прибавляет сама, и прибавлять его ещё раз - значит промотать
                // анимацию на её же начало и упереться в OutPoint на хвосте
                animation.SeekFrame(frameIndex);
                animation.Render(canvas, destination);
                anythingDrawn = anythingDrawn || HasVisiblePixels(surface);

                // ...а потом фон подкладывается под уже нарисованное
                canvas.DrawColor(BackgroundColor, SKBlendMode.DstOver);
                using (var image = surface.Snapshot())
                {
                    using (var encoded = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality))
                    {
                        frames[i] = encoded.ToArray();
                    }
                }
            }

            if (!anythingDrawn)
            {
                // Анимация не нарисовала ничего видимого ни на одном кадре: такое видео модель
                // описала бы как "пустой фон", и это описание осело бы в кэше окончательным
                return LottieRenderResult.Blank;
            }

            var duration = SelectDuration(animation.Duration, sourceFrameCount, fps, frameCount);
            return LottieRenderResult.Rendered(new(
                frames,
                FrameSize,
                FrameSize,
                fps,
                frameIndices,
                sourceFrameCount,
                duration));
        }
    }

    /// <summary>
    ///     Есть ли на кадре хоть один заметно непрозрачный пиксель.
    /// </summary>
    [SuppressMessage("Style", "IDE0063:Use simple \'using\' statement")]
    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    private static bool HasVisiblePixels(SKSurface surface)
    {
        using (var pixmap = surface.PeekPixels())
        {
            if (pixmap is null)
            {
                // Пикселей не посмотреть - пусть лучше модель увидит пустой кадр, чем стикер потеряется
                return true;
            }

            var pixels = pixmap.GetPixelSpan();
            // RGBA: альфа - каждый четвёртый байт
            for (var i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] >= VisibleAlpha)
                {
                    return true;
                }
            }
        }

        return false;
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
}

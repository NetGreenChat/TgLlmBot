using System.Text;
using SkiaSharp;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class LottieFrameRendererTests
{
    [Fact]
    public void Render_PutsStickerOnGrayBackgroundWhereWhiteStaysVisible()
    {
        var result = LottieFrameRenderer.Render(Encoding.UTF8.GetBytes(LottieSamples.WhiteCircle()));

        Assert.Equal(LottieRenderStatus.Rendered, result.Status);
        var animation = Assert.IsType<RenderedAnimation>(result.Animation);
        using var frame = SKBitmap.Decode(animation.Frames[0]);
        // Угол кадра - фон, центр - белый круг: на прежнем белом фоне круга бы не было видно
        AssertColor(LottieFrameRenderer.BackgroundColor, frame.GetPixel(5, 5));
        AssertColor(SKColors.White, frame.GetPixel(LottieFrameRenderer.FrameSize / 2, LottieFrameRenderer.FrameSize / 2));
    }

    [Fact]
    public void Render_ReportsAnimationThatDrawsNothing()
    {
        // Видео из пустых кадров модель описала бы как "пустой фон" - и это осело бы в кэше
        var result = LottieFrameRenderer.Render(Encoding.UTF8.GetBytes(LottieSamples.Invisible()));

        Assert.Equal(LottieRenderStatus.Blank, result.Status);
        Assert.Null(result.Animation);
    }

    [Fact]
    public void Render_ReportsAnimationThatSkottieDoesNotParse()
    {
        var result = LottieFrameRenderer.Render("""{"layers":[]}"""u8.ToArray());

        Assert.Equal(LottieRenderStatus.NotParsed, result.Status);
    }

    [Fact]
    public void Render_SpreadsEightFramesOverWholeLoop()
    {
        var result = LottieFrameRenderer.Render(Encoding.UTF8.GetBytes(LottieSamples.Sticker()));

        var animation = Assert.IsType<RenderedAnimation>(result.Animation);
        Assert.Equal([0, 26, 51, 77, 102, 128, 153, 179], animation.SourceFrameIndices);
        Assert.Equal(TimeSpan.FromSeconds(3), animation.SourceDuration);
    }

    private static void AssertColor(SKColor expected, SKColor actual)
    {
        // JPEG чуть сдвигает цвета
        Assert.InRange(actual.Red, expected.Red - 6, expected.Red + 6);
        Assert.InRange(actual.Green, expected.Green - 6, expected.Green + 6);
        Assert.InRange(actual.Blue, expected.Blue - 6, expected.Blue + 6);
    }
}

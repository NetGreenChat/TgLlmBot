using System.Buffers.Binary;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class DefaultAnimatedStickerRendererTests
{
    [Fact]
    public async Task RenderAsync_RendersStickerIntoSixteenFramesOverItsDuration()
    {
        var renderer = CreateRenderer(TimeSpan.FromSeconds(30));

        var result = await renderer.RenderAsync(LottieSamples.Gzip(LottieSamples.Sticker()), TestContext.Current.CancellationToken);

        Assert.False(result.IsFailed);
        var animation = result.Value;
        Assert.Equal(16, animation.Frames.Length);
        Assert.Equal(180, animation.SourceFrameCount);
        Assert.Equal(TimeSpan.FromSeconds(3), animation.SourceDuration);
        Assert.Equal(0, animation.SourceFrameIndices[0]);
        Assert.Equal(179, animation.SourceFrameIndices[^1]);
        Assert.All(animation.Frames, static frame => Assert.True(frame is [0xFF, 0xD8, ..]));
    }

    [Fact]
    public async Task RenderedVideo_IsMjpegAviWithFramesPerAnimationDuration()
    {
        var renderer = CreateRenderer(TimeSpan.FromSeconds(30));
        var rendered = await renderer.RenderAsync(LottieSamples.Gzip(LottieSamples.Sticker()), TestContext.Current.CancellationToken);
        Assert.False(rendered.IsFailed);

        var prepared = PreparedMedia.RenderedVideo(rendered.Value);

        // Видео - обычный файл, без кадров через запятую: только такой data-url принимает vLLM
        Assert.Equal(PreparedMediaKind.VideoFile, prepared.Kind);
        Assert.StartsWith("data:video/x-msvideo;base64,", prepared.DataUrl, StringComparison.Ordinal);
        Assert.DoesNotContain(',', prepared.DataUrl["data:video/x-msvideo;base64,".Length..]);
        var avi = Convert.FromBase64String(prepared.DataUrl["data:video/x-msvideo;base64,".Length..]);
        Assert.Equal(prepared.PayloadBytes, avi.Length);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(avi, 0, 4));
        Assert.Equal("AVI ", Encoding.ASCII.GetString(avi, 8, 4));
        // Заголовок потока стоит на фиксированном месте: RIFF(12) + LIST hdrl(12) + avih(8+56) + LIST strl(12) + заголовок strh(8)
        const int strh = 12 + 12 + 64 + 12 + 8;
        Assert.Equal("vids", Encoding.ASCII.GetString(avi, strh, 4));
        Assert.Equal("MJPG", Encoding.ASCII.GetString(avi, strh + 4, 4));
        var scale = BinaryPrimitives.ReadUInt32LittleEndian(avi.AsSpan(strh + 20));
        var rate = BinaryPrimitives.ReadUInt32LittleEndian(avi.AsSpan(strh + 24));
        Assert.Equal(16.0 / 3, (double) rate / scale, 6);
        Assert.Equal(16u, BinaryPrimitives.ReadUInt32LittleEndian(avi.AsSpan(strh + 32)));
    }

    [Fact]
    public async Task RenderAsync_RendersDeepestNestingTheValidatorAllows()
    {
        // Всё, что пропускает проверка, Skottie обязан переварить без проблем со стеком
        var renderer = CreateRenderer(TimeSpan.FromSeconds(30));

        var result = await renderer.RenderAsync(LottieSamples.Gzip(LottieSamples.NestedGroups(27)), TestContext.Current.CancellationToken);

        Assert.False(result.IsFailed);
        Assert.Equal(16, result.Value.Frames.Length);
    }

    [Fact]
    public async Task RenderAsync_RendersStickerWithPrecompositionsAndMasks()
    {
        var renderer = CreateRenderer(TimeSpan.FromSeconds(30));

        var result = await renderer.RenderAsync(LottieSamples.Gzip(LottieSamples.RealisticSticker(6)), TestContext.Current.CancellationToken);

        Assert.False(result.IsFailed);
        Assert.Equal(16, result.Value.Frames.Length);
    }

    [Theory]
    [InlineData(30_000)]
    [InlineData(1000)]
    public async Task RenderAsync_RejectsDeeplyNestedGroupsBeforeSkottie(int depth)
    {
        var renderer = CreateRenderer(TimeSpan.FromSeconds(30));

        var result = await renderer.RenderAsync(LottieSamples.Gzip(LottieSamples.NestedGroups(depth)), TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.False(result.IsTransientFailure);
    }

    [Fact]
    public async Task RenderAsync_RejectsNestedRepeatersBeforeSkottie()
    {
        var renderer = CreateRenderer(TimeSpan.FromSeconds(30));

        var result = await renderer.RenderAsync(LottieSamples.Gzip(LottieSamples.NestedRepeaters(100, 3)), TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.False(result.IsTransientFailure);
    }

    [Fact]
    public async Task RenderAsync_RejectsPrecompositionBombBeforeSkottie()
    {
        var renderer = CreateRenderer(TimeSpan.FromSeconds(30));

        var result = await renderer.RenderAsync(LottieSamples.Gzip(LottieSamples.PrecompositionBomb(24, 2)), TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.False(result.IsTransientFailure);
    }

    [Fact]
    public async Task RenderAsync_GivesUpWhenOutOfTimeBudget()
    {
        var renderer = CreateRenderer(TimeSpan.FromTicks(1));

        var result = await renderer.RenderAsync(LottieSamples.Gzip(LottieSamples.Sticker()), TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.False(result.IsTransientFailure);
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0x1F, 0x8B, 0x08, 0x00, 0x01, 0x02 })]
    [InlineData(new byte[] { 0x7B, 0x7D })]
    public async Task RenderAsync_RejectsNonLottieContent(byte[] content)
    {
        var renderer = CreateRenderer(TimeSpan.FromSeconds(30));

        var result = await renderer.RenderAsync(content, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.False(result.IsTransientFailure);
    }

    private static DefaultAnimatedStickerRenderer CreateRenderer(TimeSpan renderTimeout)
    {
        return new(
            new DefaultAnimatedStickerRendererOptions(renderTimeout),
            TimeProvider.System,
            NullLogger<DefaultAnimatedStickerRenderer>.Instance);
    }
}

using System.Buffers.Binary;
using System.Text;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class AnimatedStickerRenderWorkerTests
{
    [Fact]
    public void Run_WritesFramesThatParentReadsBack()
    {
        using var output = new MemoryStream();

        var exitCode = Run(LottieSamples.Sticker(), output);

        Assert.Equal(AnimatedStickerRenderWorker.RenderedExitCode, exitCode);
        var animation = Assert.IsType<RenderedAnimation>(AnimatedStickerRenderWorker.ReadResponse(output.ToArray()));
        Assert.Equal(LottieFrameRenderer.MaxFrames, animation.Frames.Length);
        Assert.Equal(180, animation.SourceFrameCount);
        Assert.Equal(60, animation.SourceFps);
        Assert.Equal(TimeSpan.FromSeconds(3), animation.SourceDuration);
        Assert.Equal(179, animation.SourceFrameIndices[^1]);
        Assert.All(animation.Frames, static frame => Assert.True(frame is [0xFF, 0xD8, ..]));
    }

    [Fact]
    public void Run_ReportsWhyThereAreNoFrames()
    {
        using var output = new MemoryStream();

        // Проверку дочерний процесс делает и сам: непроверенное он не рисует ни для кого
        Assert.Equal(AnimatedStickerRenderWorker.RejectedExitCode, Run(LottieSamples.NestedGroups(1000), output));
        Assert.Equal(AnimatedStickerRenderWorker.NotParsedExitCode, Run("""{"layers":[]}""", output));
        Assert.Equal(AnimatedStickerRenderWorker.BlankExitCode, Run(LottieSamples.Invisible(), output));
        Assert.Equal(AnimatedStickerRenderWorker.InvalidInputExitCode, Run(string.Empty, output));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Run_RefusesInputLargerThanLottieLimit()
    {
        using var input = new MemoryStream(new byte[AnimatedStickerRenderWorker.MaxLottieJsonBytes + 1]);
        using var output = new MemoryStream();

        var exitCode = AnimatedStickerRenderWorker.Run(input, output, TextWriter.Null);

        Assert.Equal(AnimatedStickerRenderWorker.InvalidInputExitCode, exitCode);
    }

    [Fact]
    public void ReadResponse_RejectsMalformedResponses()
    {
        using var output = new MemoryStream();
        Assert.Equal(AnimatedStickerRenderWorker.RenderedExitCode, Run(LottieSamples.Sticker(), output));
        var response = output.ToArray();

        // Обрезанный ответ, лишний хвост, чужая сигнатура
        Assert.Null(AnimatedStickerRenderWorker.ReadResponse(response.AsSpan(0, response.Length - 1)));
        Assert.Null(AnimatedStickerRenderWorker.ReadResponse([.. response, 0]));
        Assert.Null(AnimatedStickerRenderWorker.ReadResponse(Patch(response, 0, static x => x[0] = (byte) 'X')));
        // Кадров больше, чем рисуется, или ни одного
        Assert.Null(AnimatedStickerRenderWorker.ReadResponse(Patch(response, 36, static x => BinaryPrimitives.WriteInt32LittleEndian(x, LottieFrameRenderer.MaxFrames + 1))));
        Assert.Null(AnimatedStickerRenderWorker.ReadResponse(Patch(response, 36, static x => BinaryPrimitives.WriteInt32LittleEndian(x, 0))));
        // Длина кадра за пределами ответа
        Assert.Null(AnimatedStickerRenderWorker.ReadResponse(Patch(response, 44, static x => BinaryPrimitives.WriteInt32LittleEndian(x, int.MaxValue))));
        // Кадр - не JPEG
        Assert.Null(AnimatedStickerRenderWorker.ReadResponse(Patch(response, 48, static x => x[0] = 0)));
        Assert.Null(AnimatedStickerRenderWorker.ReadResponse(Array.Empty<byte>()));
    }

    [Fact]
    public void IsWorkerInvocation_RecognizesOnlyTheSwitchAlone()
    {
        Assert.True(AnimatedStickerRenderWorker.IsWorkerInvocation([AnimatedStickerRenderWorker.CommandLineSwitch]));
        Assert.False(AnimatedStickerRenderWorker.IsWorkerInvocation([]));
        Assert.False(AnimatedStickerRenderWorker.IsWorkerInvocation(["--environment", "Development"]));
        Assert.False(AnimatedStickerRenderWorker.IsWorkerInvocation([AnimatedStickerRenderWorker.CommandLineSwitch, "extra"]));
    }

    [Fact]
    public void CreateStartInfo_StartsThisApplicationWithWorkerSwitch()
    {
        var startInfo = AnimatedStickerRenderWorker.CreateStartInfo();

        Assert.NotNull(startInfo);
        Assert.True(File.Exists(startInfo.FileName));
        Assert.Equal(AnimatedStickerRenderWorker.CommandLineSwitch, startInfo.ArgumentList[^1]);
        // Тесты - чужой для бота процесс: запускается не он, а сама сборка бота - через dotnet,
        // а в самодостаточной публикации (как в Linux-контейнере) - через исполняемый файл бота
        var botAssembly = typeof(AnimatedStickerRenderWorker).Assembly.Location;
        if (Path.GetFileNameWithoutExtension(startInfo.FileName) is "dotnet")
        {
            Assert.Equal([botAssembly, AnimatedStickerRenderWorker.CommandLineSwitch], startInfo.ArgumentList);
        }
        else
        {
            var botAppHost = Path.Combine(
                Path.GetDirectoryName(botAssembly) ?? string.Empty,
                Path.GetFileNameWithoutExtension(botAssembly) + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
            Assert.Equal(botAppHost, startInfo.FileName);
            Assert.Equal([AnimatedStickerRenderWorker.CommandLineSwitch], startInfo.ArgumentList);
        }
        Assert.True(startInfo is { RedirectStandardInput: true, RedirectStandardOutput: true, RedirectStandardError: true, UseShellExecute: false });
    }

    private static int Run(string json, MemoryStream output)
    {
        output.SetLength(0);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return AnimatedStickerRenderWorker.Run(input, output, TextWriter.Null);
    }

    private static byte[] Patch(byte[] source, int offset, SpanAction patch)
    {
        var copy = source.ToArray();
        patch(copy.AsSpan(offset));
        return copy;
    }

    private delegate void SpanAction(Span<byte> span);
}

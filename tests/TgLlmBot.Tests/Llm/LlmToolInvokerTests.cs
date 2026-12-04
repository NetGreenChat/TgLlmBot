using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using TgLlmBot.Services.Llm;

namespace TgLlmBot.Tests.Llm;

public class LlmToolInvokerTests
{
    [Fact]
    public void NormalizeResult_TurnsMcpTextIntoPlainString()
    {
        Assert.Equal("{\"a\":1}", LlmToolInvoker.NormalizeResult(new TextContent("{\"a\":1}")));
        Assert.Equal(
            "первый" + Environment.NewLine + "второй",
            LlmToolInvoker.NormalizeResult(new AIContent[] { new TextContent("первый"), new TextContent("второй") }));
        Assert.Equal("строка", LlmToolInvoker.NormalizeResult("строка"));
        Assert.Null(LlmToolInvoker.NormalizeResult(null));
    }

    [Fact]
    public void NormalizeResult_CompactsJson()
    {
        var element = JsonSerializer.SerializeToElement(new
        {
            provider = "Провайдер",
            capabilities = new
            {
                image = true
            }
        }, AIJsonUtilities.DefaultOptions);

        Assert.Equal("{\"provider\":\"Провайдер\",\"capabilities\":{\"image\":true}}", LlmToolInvoker.NormalizeResult(element));
        Assert.Equal("текст", LlmToolInvoker.NormalizeResult(JsonSerializer.SerializeToElement("текст")));
    }

    [Fact]
    public void NormalizeResult_KeepsNonTextContentAsIs()
    {
        var image = new DataContent(new byte[] { 1, 2, 3 }, "image/png");
        AIContent[] mixed = [new TextContent("подпись"), image];

        Assert.Same(image, LlmToolInvoker.NormalizeResult(image));
        Assert.Same(mixed, LlmToolInvoker.NormalizeResult(mixed));
    }

    [Fact]
    public async Task InvokeAsync_ReturnsExplanationWhenToolHangs()
    {
        var invoker = new LlmToolInvoker(TimeSpan.FromMilliseconds(200), NullLogger<LlmToolInvoker>.Instance);
        var hanging = AIFunctionFactory.Create(
            static async (CancellationToken cancellationToken) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return "never";
            },
            "slow_search",
            "Висит");
        var stopwatch = Stopwatch.StartNew();

        var result = await invoker.InvokeAsync(Context(hanging), TestContext.Current.CancellationToken);

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));
        var text = Assert.IsType<string>(result);
        Assert.Contains("slow_search не ответил", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvokeAsync_PropagatesCallerCancellation()
    {
        var invoker = new LlmToolInvoker(TimeSpan.FromSeconds(30), NullLogger<LlmToolInvoker>.Instance);
        var hanging = AIFunctionFactory.Create(
            static async (CancellationToken cancellationToken) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return "never";
            },
            "slow_search",
            "Висит");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await invoker.InvokeAsync(Context(hanging), cancellation.Token));
    }

    [Fact]
    public async Task InvokeAsync_NormalizesResultOfMcpLikeTool()
    {
        var invoker = new LlmToolInvoker(TimeSpan.FromSeconds(30), NullLogger<LlmToolInvoker>.Instance);
        var tool = AIFunctionFactory.Create(static () => new TextContent("{\"ok\":true}"), "get_status", "Статус");

        var result = await invoker.InvokeAsync(Context(tool), TestContext.Current.CancellationToken);

        Assert.Equal("{\"ok\":true}", result);
    }

    private static FunctionInvocationContext Context(AIFunction function)
    {
        return new()
        {
            Function = function,
            Arguments = new AIFunctionArguments(),
            CallContent = new FunctionCallContent("call_1", function.Name)
        };
    }
}

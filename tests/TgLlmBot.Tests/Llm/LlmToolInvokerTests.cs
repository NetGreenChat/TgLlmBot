using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using TgLlmBot.Services.Llm;

namespace TgLlmBot.Tests.Llm;

public class LlmToolInvokerTests
{
    [Fact]
    public void ToText_TurnsMcpTextIntoPlainString()
    {
        Assert.Equal("{\"a\":1}", LlmToolInvoker.ToText(new TextContent("{\"a\":1}")));
        Assert.Equal(
            "первый" + Environment.NewLine + "второй",
            LlmToolInvoker.ToText(new AIContent[] { new TextContent("первый"), new TextContent("второй") }));
        Assert.Equal("строка", LlmToolInvoker.ToText("строка"));
        Assert.Null(LlmToolInvoker.ToText(null));
    }

    [Fact]
    public void ToText_CompactsJson()
    {
        var element = JsonSerializer.SerializeToElement(new
        {
            provider = "Провайдер",
            capabilities = new
            {
                image = true
            }
        }, AIJsonUtilities.DefaultOptions);

        Assert.Equal("{\"provider\":\"Провайдер\",\"capabilities\":{\"image\":true}}", LlmToolInvoker.ToText(element));
        Assert.Equal("текст", LlmToolInvoker.ToText(JsonSerializer.SerializeToElement("текст")));
    }

    [Fact]
    public void ToText_WritesNonTextContentAsCompactJson()
    {
        // Коннектор OpenAI записал бы такой результат JSON-ом сам - только с отступами
        var image = new DataContent(new byte[] { 1, 2, 3 }, "image/png");
        AIContent[] mixed = [new TextContent("подпись"), image];

        var imageText = Assert.IsType<string>(LlmToolInvoker.ToText(image));
        var mixedText = Assert.IsType<string>(LlmToolInvoker.ToText(mixed));

        using var imageJson = JsonDocument.Parse(imageText);
        Assert.Equal("data:image/png;base64,AQID", imageJson.RootElement.GetProperty("uri").GetString());
        using var mixedJson = JsonDocument.Parse(mixedText);
        Assert.Equal("подпись", mixedJson.RootElement[0].GetProperty("text").GetString());
        Assert.Equal("data:image/png;base64,AQID", mixedJson.RootElement[1].GetProperty("uri").GetString());
        // Одной строкой и с кириллицей как есть
        Assert.DoesNotContain('\n', mixedText);
        Assert.Contains("подпись", mixedText, StringComparison.Ordinal);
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

    [Fact]
    public async Task InvokeAsync_CutsHugeTextResultWithExplicitNote()
    {
        var invoker = new LlmToolInvoker(TimeSpan.FromSeconds(30), 1000, NullLogger<LlmToolInvoker>.Instance);
        var tool = AIFunctionFactory.Create(static () => new TextContent(new string('x', 5000)), "get_file_contents", "Файл");

        var result = await invoker.InvokeAsync(Context(tool), TestContext.Current.CancellationToken);

        var text = Assert.IsType<string>(result);
        Assert.StartsWith(new string('x', 1000) + Environment.NewLine, text, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 1001), text, StringComparison.Ordinal);
        Assert.EndsWith("[Результат инструмента обрезан: он слишком длинный, показаны первые 1000 из 5000 символов. Что было дальше, ты не видел - не выдумывай это.]", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvokeAsync_DoesNotSplitSurrogatePairWhenCutting()
    {
        var invoker = new LlmToolInvoker(TimeSpan.FromSeconds(30), 10, NullLogger<LlmToolInvoker>.Instance);
        var tool = AIFunctionFactory.Create(static () => new string('x', 9) + "😀" + new string('y', 100), "search", "Поиск");

        var result = await invoker.InvokeAsync(Context(tool), TestContext.Current.CancellationToken);

        var text = Assert.IsType<string>(result);
        Assert.StartsWith(new string('x', 9) + Environment.NewLine, text, StringComparison.Ordinal);
        Assert.Contains("показаны первые 9 из 111 символов", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvokeAsync_CutsHugeBinaryResultMeasuredLikeConnector()
    {
        var invoker = new LlmToolInvoker(TimeSpan.FromSeconds(30), 1000, NullLogger<LlmToolInvoker>.Instance);
        // Двоичный файл из GitHub MCP: коннектор записал бы его в запрос JSON-ом с base64
        var tool = AIFunctionFactory.Create(
            static () => new AIContent[] { new TextContent("successfully downloaded binary file"), new DataContent(new byte[100_000], "application/octet-stream") },
            "get_file_contents",
            "Файл");

        var result = await invoker.InvokeAsync(Context(tool), TestContext.Current.CancellationToken);

        var text = Assert.IsType<string>(result);
        Assert.Contains("successfully downloaded binary file", text, StringComparison.Ordinal);
        Assert.Contains("[Результат инструмента обрезан", text, StringComparison.Ordinal);
        Assert.True(text.Length < 1300);
    }

    [Fact]
    public async Task InvokeAsync_KeepsResultWithinDefaultLimitIntact()
    {
        var invoker = new LlmToolInvoker(TimeSpan.FromSeconds(30), NullLogger<LlmToolInvoker>.Instance);
        var exact = new string('я', LlmToolInvoker.DefaultMaxResultChars);
        var tool = AIFunctionFactory.Create(() => exact, "get_file_contents", "Файл");
        var huge = AIFunctionFactory.Create(static () => new string('я', 3 * LlmToolInvoker.DefaultMaxResultChars), "get_file_contents", "Файл");

        var kept = await invoker.InvokeAsync(Context(tool), TestContext.Current.CancellationToken);
        var cut = await invoker.InvokeAsync(Context(huge), TestContext.Current.CancellationToken);

        Assert.Equal(exact, kept);
        Assert.StartsWith(exact + Environment.NewLine, Assert.IsType<string>(cut), StringComparison.Ordinal);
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

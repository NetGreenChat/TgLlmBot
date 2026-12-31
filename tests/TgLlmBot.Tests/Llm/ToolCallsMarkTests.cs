using Microsoft.Extensions.AI;
using TgLlmBot.Services.Llm;

namespace TgLlmBot.Tests.Llm;

public class ToolCallsMarkTests
{
    [Fact]
    public void Format_ShowsNumberOfCallsAndNothingWithoutThem()
    {
        Assert.Equal("[🛠️x3]", ToolCallsMark.Format(3));
        Assert.Equal("[🛠️x31]", ToolCallsMark.Format(31));
        Assert.Empty(ToolCallsMark.Format(0));
    }

    [Fact]
    public void Count_CountsEveryCallOfEveryRound()
    {
        // В первом раунде модель вызвала два инструмента сразу, во втором - ещё один
        var response = new ChatResponse(
        [
            new(ChatRole.Assistant, [new TextContent("Сейчас поищу"), new FunctionCallContent("call_1", "web_search_exa"), new FunctionCallContent("call_2", "web_search_exa")]),
            new(ChatRole.Tool, [new FunctionResultContent("call_1", "а"), new FunctionResultContent("call_2", "б")]),
            new(ChatRole.Assistant, [new FunctionCallContent("call_3", "web_fetch_exa")]),
            new(ChatRole.Tool, [new FunctionResultContent("call_3", "в")]),
            new(ChatRole.Assistant, "Нашёл")
        ]);

        Assert.Equal(3, ToolCallsMark.Count(response));
        Assert.Equal(0, ToolCallsMark.Count(new(new ChatMessage(ChatRole.Assistant, "Из головы"))));
    }

    [Theory]
    // Отметка, которую поставил бот, - отдельной строкой, что бы за ней ни шло
    [InlineData("[🛠️x3]\nСейчас −5 °C", "Сейчас −5 °C")]
    [InlineData("[🛠️x3]\r\nСейчас −5 °C", "Сейчас −5 °C")]
    [InlineData("[🛠️x12]\n- первое\n- второе", "- первое\n- второе")]
    [InlineData("[🛠️x1]\nхз", "хз")]
    [InlineData("[🛠️x1]", "")]
    // Отметка, которую модель написала сама, - бывает и на одной строке с ответом, и без невидимого U+FE0F
    [InlineData("[🛠️x3] Сейчас −5 °C", "Сейчас −5 °C")]
    [InlineData("[🛠️x3] **Сейчас** −5 °C", "**Сейчас** −5 °C")]
    [InlineData("[🛠x3] Сейчас −5 °C", "Сейчас −5 °C")]
    public void Strip_RemovesLeadingMark(string text, string expected)
    {
        Assert.Equal(expected, ToolCallsMark.Strip(text).ToString());
    }

    [Theory]
    // Ответ о самой отметке
    [InlineData("[🛠️x3] - это отметка о вызовах инструментов")]
    [InlineData("[🛠️x3] — это отметка о вызовах инструментов")]
    [InlineData("[🛠️x3]  — это отметка о вызовах инструментов")]
    [InlineData("[🛠️x3] значит, что я трижды вызывал инструменты")]
    [InlineData("[🛠️x3]: три вызова инструментов")]
    [InlineData("`[🛠️x3]` - это отметка о вызовах инструментов")]
    [InlineData("Отметка [🛠️x3] значит, что я трижды вызывал инструменты")]
    // Похожее, но не отметка
    [InlineData("[🛠️] Починил")]
    [InlineData("[x3] Сейчас −5 °C")]
    [InlineData("Сейчас −5 °C")]
    [InlineData("")]
    public void Strip_LeavesOtherTextAsIs(string text)
    {
        Assert.Equal(text, ToolCallsMark.Strip(text).ToString());
    }
}

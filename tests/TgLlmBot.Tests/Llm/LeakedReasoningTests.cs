using TgLlmBot.Services.Llm;

namespace TgLlmBot.Tests.Llm;

public class LeakedReasoningTests
{
    [Fact]
    public void Strip_KeepsTextWithoutReasoningTags()
    {
        const string answer = "Чёрный кот выпрашивает пиццу.";

        Assert.Same(answer, LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_RemovesReasoningBeforeClosingTagWithCheckpointSuffix()
    {
        // Так выглядел ответ Hy4-flash: блок рассуждений закрыт сразу, рассуждения ушли в текст
        // ответа, а второй закрывающий тег vLLM оставил в content
        const string answer = "Context: the user is testing whether I can see GIFs. Keep concise.</think:opensource>Умею. Это «Хороший, плохой, злой».";

        Assert.Equal("Умею. Это «Хороший, плохой, злой».", LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_RemovesWholeThinkBlockAtTheStart()
    {
        const string answer = "<think>\nНадо ответить коротко.\n</think>\n\nКоротко: да.";

        Assert.Equal("Коротко: да.", LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_TakesTextAfterTheLastClosingTag()
    {
        const string answer = "</think:opensource>Reviewing the attached sticker.</think:opensource>Это лисёнок.";

        Assert.Equal("Это лисёнок.", LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_ReturnsEmptyTextWhenNothingFollowsTheTag()
    {
        Assert.Equal(string.Empty, LeakedReasoning.Strip("Сначала подумаю, что ответить.</think>  \n"));
    }

    [Fact]
    public void Strip_KeepsTagsInInlineCode()
    {
        const string answer = "Парсер vLLM режет вывод по `</think>`, а всё после тега считает ответом.";

        Assert.Same(answer, LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_KeepsTagsInCodeBlock()
    {
        const string answer = "Шаблон выглядит так:\n\n```jinja\n{{- '</think:opensource>' -}}\n```\n\nТег закрывает рассуждения.";

        Assert.Same(answer, LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_KeepsTalkAboutTagsWithOpeningTagInTheMiddle()
    {
        const string answer = "Рассуждения стоят между <think> и </think>, потом идёт ответ.";

        Assert.Same(answer, LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_FindsTagAfterCodeOfAnotherParagraph()
    {
        // Непарная обратная кавычка в рассуждениях не должна прятать тег в «код» до конца текста
        const string answer = "Тут кавычка ` без пары.\n\nДумаю дальше.</think>Ответ с `кодом`.";

        Assert.Equal("Ответ с `кодом`.", LeakedReasoning.Strip(answer));
    }
}

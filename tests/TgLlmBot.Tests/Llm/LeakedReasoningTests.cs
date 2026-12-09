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
    public void Strip_KeepsAnswerThatTheModelClosedWithTheTag()
    {
        // Модель написала ответ и закрыла его тегом, будто это были рассуждения
        const string answer = "На меме — Дженсен Хуанг, основатель NVIDIA.</think:opensource>  \n";

        Assert.Equal("На меме — Дженсен Хуанг, основатель NVIDIA.", LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_TakesFirstPieceWhenNothingFollowsTheLastTag()
    {
        // После первого тега модель продолжила уже не по делу и снова закрыла блок
        const string answer = "На меме — Дженсен Хуанг.</think:opensource>А ещё на картинке бронежилет.</think:opensource>";

        Assert.Equal("На меме — Дженсен Хуанг.", LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_ReturnsEmptyTextForBlockThatIsOnlyReasoning()
    {
        Assert.Equal(string.Empty, LeakedReasoning.Strip("<think>\nСначала подумаю, что ответить.\n</think>  \n"));
    }

    [Fact]
    public void Strip_TreatsSuffixedOpeningTagInTheMiddleAsLeak()
    {
        const string answer = "Пингвин с ножом. <think:opensource>Новое сообщение от vanbukin, нужно ответить.</think:opensource>Это мем «улыбаюсь, но нож настоящий».";

        Assert.Equal("Это мем «улыбаюсь, но нож настоящий».", LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_KeepsAnswerBeforeReasoningBlockWhenNothingFollowsIt()
    {
        const string answer = "Пингвин с ножом. <think:opensource>Новое сообщение от vanbukin, нужно ответить.</think:opensource>";

        Assert.Equal("Пингвин с ножом.", LeakedReasoning.Strip(answer));
    }

    [Fact]
    public void Strip_DropsReasoningBlockLeftOpenAtTheEnd()
    {
        const string answer = "Чёрный кот выпрашивает пиццу. <think:opensource>Проверю, всё ли я описал";

        Assert.Equal("Чёрный кот выпрашивает пиццу.", LeakedReasoning.Strip(answer));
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

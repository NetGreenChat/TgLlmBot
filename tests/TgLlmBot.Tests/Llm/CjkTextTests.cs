using TgLlmBot.Services.Llm;

namespace TgLlmBot.Tests.Llm;

public class CjkTextTests
{
    [Theory]
    [InlineData("org chart六大 компаний")]
    [InlineData("ただ медленнее")]
    [InlineData("한국어")]
    [InlineData("запятая，как в китайском")]
    [InlineData("¯\\_(ツ)_/¯")]
    public void Contains_FindsCjkCharacters(string text)
    {
        Assert.True(CjkText.Contains(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Обычный русский текст — с тире, «кавычками», № 5 и μ/λ/σ")]
    [InlineData("Emoji ❤️ 🚀 и стрелка →")]
    public void Contains_IgnoresTextWithoutCjk(string? text)
    {
        Assert.False(CjkText.Contains(text));
    }

    [Theory]
    [InlineData("Переведи на китайский")]
    [InlineData("как по-японски будет «кот»?")]
    [InlineData("Что пишут в Корее?")]
    [InlineData("распиши иероглифы")]
    [InlineData("напиши хираганой")]
    [InlineData("Translate to Chinese please")]
    [InlineData("what does this kanji mean")]
    public void MentionsCjkLanguage_FindsLanguagesAndScripts(string text)
    {
        Assert.True(CjkText.MentionsCjkLanguage(text));
    }

    [Theory]
    [InlineData("Дай рецепт вяленой корейки")]
    [InlineData("Купил мандарины к Новому году")]
    [InlineData("Подпишись на канал")]
    [InlineData("Кит выбросился на берег")]
    [InlineData("Корень проблемы в другом")]
    public void MentionsCjkLanguage_IgnoresLookalikeWords(string text)
    {
        Assert.False(CjkText.MentionsCjkLanguage(text));
    }

    [Fact]
    public void MayBeNeeded_LooksAtEveryText()
    {
        Assert.False(CjkText.MayBeNeeded(["Альфа, что тут?", null, "Описание картинки: схема из шести рамок"]));
        Assert.True(CjkText.MayBeNeeded(["Альфа, переведи", null, "我今天很累"]));
    }
}

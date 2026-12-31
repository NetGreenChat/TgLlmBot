using System.Text.RegularExpressions;
using TgLlmBot.Commands.ChatWithLlm.Services;
using TgLlmBot.Configuration.Options.Llm;
using TgLlmBot.Configuration.TypedConfiguration.Llm;
using TgLlmBot.Services.Llm;

namespace TgLlmBot.Tests.Llm;

public class LlmChatSystemPromptTests
{
    private static readonly LlmCapabilitiesConfiguration Capabilities = LlmCapabilitiesConfiguration.Convert(new LlmCapabilitiesOptions
    {
        Image = true,
        Video = true
    });

    [Fact]
    public void Build_ContainsNoTimestampAndIsStable()
    {
        var first = LlmChatSystemPrompt.Build("Альфа", "alpha_test_bot", Capabilities);
        var second = LlmChatSystemPrompt.Build("Альфа", "alpha_test_bot", Capabilities);

        Assert.Equal(first, second);
        // В примере заголовка есть дата, но текущего времени в промпте нет
        Assert.DoesNotMatch(new Regex(@"\b(?!2026-10-09)\d{4}-\d{2}-\d{2}\b"), first);
        Assert.DoesNotContain("Текущая дата и время по UTC: `", first, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_ExplainsServiceLinesOfTheTranscript()
    {
        var prompt = LlmChatSystemPrompt.Build("Альфа", null, Capabilities);

        // Где искать текущее время
        Assert.Contains(ChatTranscriptFormat.CurrentTimeNotePrefix, prompt, StringComparison.Ordinal);
        // Эфемерные сообщения
        Assert.Contains("скрытое служебное сообщение бота", prompt, StringComparison.Ordinal);
        // Вложения, известные только по метаданным
        Assert.Contains("содержимое недоступно, известны только метаданные", prompt, StringComparison.Ordinal);
        // Ранние сообщения ветки
        Assert.Contains("[Ниже - более ранние сообщения ветки реплаев", prompt, StringComparison.Ordinal);
        // Дополнительная просьба: где её искать и что делать, если её нет
        Assert.Contains($"между строками «{ChatTranscriptFormat.AppliedCustomPromptStartPrefix}...]» и «{ChatTranscriptFormat.AppliedCustomPromptEndPrefix}...]»", prompt, StringComparison.Ordinal);
        Assert.Contains("отвечай в своём обычном стиле", prompt, StringComparison.Ordinal);
        Assert.Contains(ChatTranscriptFormat.NoCustomPromptNote, prompt, StringComparison.Ordinal);
        // Вложения собственных сообщений бота
        Assert.Contains(ChatTranscriptFormat.BotAttachmentsNotePrefix + "вложение - ...]", prompt, StringComparison.Ordinal);
        // Медиа-части и описание того же вложения в истории
        Assert.Contains("медиа-частями прямо перед новым сообщением", prompt, StringComparison.Ordinal);
        Assert.Contains("В истории у того же вложения может стоять и его описание", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_ExplainsToolCallsMarkAndForbidsWritingIt()
    {
        var prompt = LlmChatSystemPrompt.Build("Альфа", null, Capabilities);

        // Модель может объяснить отметку участникам...
        Assert.Contains($"начинается с отметки вида {ToolCallsMark.Format(3)}", prompt, StringComparison.Ordinal);
        Assert.Contains("число - сколько было вызовов", prompt, StringComparison.Ordinal);
        // ...но ставит её бот
        Assert.Contains("дописывает отметку при отправке", prompt, StringComparison.Ordinal);
        Assert.Contains("Сам такую отметку никогда не пиши", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_TellsToAddressMembersByNameAndNotByWhatTheNicknameSuggests()
    {
        var prompt = LlmChatSystemPrompt.Build("Альфа", "alpha_test_bot", Capabilities);

        // Создатель подписан так же, как в заголовках его сообщений: по голому «vanbukin» модель
        // имени не знала и выдумывала его из ника
        Assert.Contains("создатель - Roman Bukin (@vanbukin).", prompt, StringComparison.Ordinal);
        Assert.Contains("дальше автор: его имя в Telegram и в скобках ник (username)", prompt, StringComparison.Ordinal);
        Assert.Contains("Ник (username в скобках) - это не имя", prompt, StringComparison.Ordinal);
        Assert.Contains("по нику @vanbukin нельзя заключить, что человека зовут Ваня", prompt, StringComparison.Ordinal);
        Assert.Contains("обращайся по нику ровно так, как он написан", prompt, StringComparison.Ordinal);
    }
}

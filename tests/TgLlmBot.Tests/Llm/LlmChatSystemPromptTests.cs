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
        var first = LlmChatSystemPrompt.Build("Альфа", "alpha_test_bot", Capabilities, AppliedCustomPrompt.None, "Иван (@ivan)");
        var second = LlmChatSystemPrompt.Build("Альфа", "alpha_test_bot", Capabilities, AppliedCustomPrompt.None, "Иван (@ivan)");

        Assert.Equal(first, second);
        // В примере заголовка есть дата, но текущего времени в промпте нет
        Assert.DoesNotMatch(new Regex(@"\b(?!2026-10-09)\d{4}-\d{2}-\d{2}\b"), first);
        Assert.DoesNotContain("Текущая дата и время по UTC: `", first, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_ExplainsServiceLinesOfTheTranscript()
    {
        var prompt = LlmChatSystemPrompt.Build("Альфа", null, Capabilities, AppliedCustomPrompt.None, "Иван (@ivan)");

        // Где искать текущее время
        Assert.Contains(ChatTranscriptFormat.CurrentTimeNotePrefix, prompt, StringComparison.Ordinal);
        // Эфемерные сообщения
        Assert.Contains("скрытое служебное сообщение бота", prompt, StringComparison.Ordinal);
        // Вложения, известные только по метаданным
        Assert.Contains("содержимое недоступно, известны только метаданные", prompt, StringComparison.Ordinal);
        // Ранние сообщения ветки
        Assert.Contains("[Ниже - более ранние сообщения ветки реплаев", prompt, StringComparison.Ordinal);
        Assert.Contains(ChatTranscriptFormat.NoCustomPromptNote, prompt, StringComparison.Ordinal);
        // Вложения собственных сообщений бота
        Assert.Contains(ChatTranscriptFormat.BotAttachmentsNotePrefix + "вложение - ...]", prompt, StringComparison.Ordinal);
        // Медиа-части в истории
        Assert.Contains("и в новом сообщении, и в истории - в строке написано «это медиа-часть N этого запроса»", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_TellsToAddressMembersByNameAndNotByWhatTheNicknameSuggests()
    {
        var prompt = LlmChatSystemPrompt.Build("Альфа", "alpha_test_bot", Capabilities, AppliedCustomPrompt.None, "Roman Bukin (@vanbukin)");

        // Создатель подписан так же, как в заголовках его сообщений: по голому «vanbukin» модель
        // имени не знала и выдумывала его из ника
        Assert.Contains("создатель - Roman Bukin (@vanbukin).", prompt, StringComparison.Ordinal);
        Assert.Contains("дальше автор: его имя в Telegram и в скобках ник (username)", prompt, StringComparison.Ordinal);
        Assert.Contains("Ник (username в скобках) - это не имя", prompt, StringComparison.Ordinal);
        Assert.Contains("по нику @vanbukin нельзя заключить, что человека зовут Ваня", prompt, StringComparison.Ordinal);
        Assert.Contains("обращайся по нику ровно так, как он написан", prompt, StringComparison.Ordinal);
    }
}

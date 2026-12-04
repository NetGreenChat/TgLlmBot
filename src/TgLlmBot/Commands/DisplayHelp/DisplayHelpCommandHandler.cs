using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Limits;
using TgLlmBot.Commands.Shared.Replies;
using TgLlmBot.Commands.Sticker;
using TgLlmBot.Services.Telegram.Markdown;

namespace TgLlmBot.Commands.DisplayHelp;

public class DisplayHelpCommandHandler : AbstractCommandHandler<DisplayHelpCommand>
{
    private readonly ITelegramCommandResponder _responder;
    private readonly string _response;

    public DisplayHelpCommandHandler(
        DisplayHelpCommandHandlerOptions options,
        ITelegramCommandResponder responder,
        ITelegramMarkdownConverter markdownConverter)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(responder);
        ArgumentNullException.ThrowIfNull(markdownConverter);
        _response = markdownConverter.ConvertToSolidTelegramMarkdown(BuildHelpMarkdown(options.BotName, options.IsUsageAvailable));
        _responder = responder;
    }

    public override async Task HandleAsync(DisplayHelpCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        await _responder.ReplyAsync(command.Message, _response, ParseMode.MarkdownV2, cancellationToken);
    }

    /// <summary>
    ///     Текст справки в обычном Markdown - до конвертации в MarkdownV2 Telegram.
    /// </summary>
    /// <param name="botName">Имя, по которому к боту обращаются.</param>
    /// <param name="isUsageAvailable">Есть ли команда <c>!usage</c> (только у платной LLM).</param>
    public static string BuildHelpMarkdown(string botName, bool isUsageAvailable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(botName);
        var stickers = string.Join(", ", SendStickerCommandHandler.StickerNames.Select(static x => $"`{x}`"));
        var builder = new StringBuilder();
        builder.Append('`').Append(botName).Append('`').AppendLine(" - префикс для того чтобы задать вопрос LLM");
        builder.AppendLine();
        builder.AppendLine("Например:");
        builder.Append('`').Append(botName).Append(" напиши Hello World на C#").Append('`').AppendLine();
        builder.AppendLine();
        builder.AppendLine("Ещё можно упомянуть бота через @ или ответить на его сообщение, а в личке с ботом префикс не нужен вовсе");
        builder.AppendLine();
        builder.Append("Картинки, стикеры, гифки и видео бот тоже понимает: пришли вложение с подписью, начинающейся с `").Append(botName)
            .AppendLine("`, или ответь такой подписью на сообщение с ним");
        builder.AppendLine();
        builder.AppendLine(
            "Пачку картинок можно отправить одним альбомом - бот разглядит их все и запомнит, в каком порядке они шли. Анимированные стикеры, гифки и видео он смотрит целиком, по кадрам, а вот звука не слышит. Всё, что присылают в чат, он разглядывает и запоминает сам, так что спрашивать про вложение можно и потом");
        builder.AppendLine();
        builder.AppendLine();
        builder.AppendLine("Список команд:");
        builder.AppendLine();
        AppendCommand(builder, CommandNames.Ping, "проверка работоспособности бота");
        AppendCommand(builder, CommandNames.Model, "отображает текущую используемую LLM и endpoint к которому идут обращения");
        AppendCommand(builder, CommandNames.Repo, "ссылка на GitHub репозиторий с исходным кодом бота");
        if (isUsageAvailable)
        {
            AppendCommand(builder, CommandNames.Usage, "статистика использования API ключа");
        }

        AppendCommand(builder, CommandNames.SetChatPrompt,
            $"модифицирует системный промпт по-умолчанию (для всего чата) произвольным образом (например: `{CommandNames.SetChatPrompt} общайся на древнерусском`). Только для администраторов чата");
        AppendCommand(builder, CommandNames.ResetChatPrompt, "сбрасывает системный промпт по-умолчанию (для всего чата) на стандартный. Только для администраторов чата");
        AppendCommand(builder, CommandNames.ShowChatPrompt, "показывает текущий системный промпт по-умолчанию (для всего чата)");
        AppendCommand(builder, CommandNames.SetPersonalPrompt,
            $"модифицирует системный промпт для общения конкретно с тобой произвольным образом (например: `{CommandNames.SetPersonalPrompt} отвечай кратко`). Имеет приоритет над `{CommandNames.SetChatPrompt}`");
        AppendCommand(builder, CommandNames.ResetPersonalPrompt, "сбрасывает системный промпт для общения конкретно с тобой на стандартный");
        AppendCommand(builder, CommandNames.ShowPersonalPrompt, "показывает текущий системный промпт для общения конкретно с тобой");
        AppendCommand(builder, CommandNames.SetLimit,
            $"устанавливает пользователю лимит на общение с LLM: команду нужно отправить реплаем на сообщение того, кому ставится лимит, и указать количество сообщений в день (например: `{CommandNames.SetLimit} 5`); `{CommandNames.SetLimit} {DailyLimitArgument.RemoveKeyword}` снимает персональный лимит. Только для администраторов чата");
        AppendCommand(builder, CommandNames.SetChatLimit,
            $"устанавливает всем участникам чата общий лимит на общение с LLM (количество сообщений в день на каждого; например: `{CommandNames.SetChatLimit} 5`); `{CommandNames.SetChatLimit} {DailyLimitArgument.RemoveKeyword}` снимает общий лимит. Персональный `{CommandNames.SetLimit}` имеет приоритет над ним. Только для администраторов чата");
        AppendCommand(builder, CommandNames.Sticker, $"отправляет в чат стикер по названию (доступны: {stickers}; например: `{CommandNames.Sticker} hands`)");
        return builder.ToString();
    }

    private static void AppendCommand(StringBuilder builder, string name, string description)
    {
        builder.Append("* `").Append(name).Append("` - ").AppendLine(description);
    }
}

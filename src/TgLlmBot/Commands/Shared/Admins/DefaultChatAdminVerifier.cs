using System;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace TgLlmBot.Commands.Shared.Admins;

public sealed class DefaultChatAdminVerifier : IChatAdminVerifier
{
    private readonly ITelegramBotClient _bot;

    public DefaultChatAdminVerifier(ITelegramBotClient bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        _bot = bot;
    }

    public async Task<bool> IsAdminAsync(Message message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        switch (message.Chat.Type)
        {
            case ChatType.Private:
                return true;
            case ChatType.Group:
            case ChatType.Supergroup:
                break;
            default:
                return false;
        }

        // Анонимный администратор пишет от имени самой группы: From у него - служебный
        // GroupAnonymousBot, которого нет среди администраторов. От имени чужого чата (своего
        // канала, привязанного канала) пишут и обычные участники - это не администратор
        if (message.SenderChat is { } senderChat)
        {
            return senderChat.Id == message.Chat.Id;
        }

        if (message.From is not { } from)
        {
            return false;
        }

        var member = await _bot.GetChatMember(message.Chat.Id, from.Id, cancellationToken);
        return member switch
        {
            ChatMemberOwner => true,
            ChatMemberAdministrator administrator => administrator.CanChangeInfo || administrator.CanRestrictMembers,
            _ => false
        };
    }
}

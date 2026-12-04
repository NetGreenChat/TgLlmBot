using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Services.DataAccess.TelegramMessages;
using TgLlmBot.Services.Resources;

namespace TgLlmBot.Commands.Sticker;

public class SendStickerCommandHandler : AbstractCommandHandler<SendStickerCommand>
{
    /// <summary>
    ///     Доступные стикеры: название - картинка. Название сравнивается с аргументом команды
    ///     целиком и без учёта регистра: по подстроке <c>!sticker balzac</c> находил <c>alz</c>.
    /// </summary>
    private static readonly FrozenDictionary<string, StickerImage> Stickers = new Dictionary<string, StickerImage>(StringComparer.OrdinalIgnoreCase)
    {
        ["alz"] = new(EmbeddedResources.AlzJpg, "alz.jpg"),
        ["hands"] = new(EmbeddedResources.HandsJpg, "hands.jpg")
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly string AvailableStickers = string.Join(", ", Stickers.Keys.Order(StringComparer.Ordinal));

    private readonly TelegramBotClient _bot;

    private readonly ITelegramMessageStorage _storage;

    public SendStickerCommandHandler(ITelegramMessageStorage storage, TelegramBotClient bot)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(bot);
        _storage = storage;
        _bot = bot;
    }

    /// <summary>
    ///     Названия доступных стикеров через запятую.
    /// </summary>
    public static string AvailableStickerNames => AvailableStickers;

    /// <summary>
    ///     Находит стикер по названию: целиком, без учёта регистра и пробелов по краям.
    /// </summary>
    public static bool IsKnownSticker(string? name)
    {
        return !string.IsNullOrWhiteSpace(name) && Stickers.ContainsKey(name.Trim());
    }

    public override async Task HandleAsync(SendStickerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        if (!Stickers.TryGetValue(command.Arguments.Trim(), out var sticker))
        {
            var hint = await _bot.SendMessage(
                command.Message.Chat,
                $"Стикер отсутствует. Доступные стикеры: {AvailableStickers}",
                replyParameters: new()
                {
                    MessageId = command.Message.MessageId
                },
                cancellationToken: cancellationToken);
            await _storage.StoreMessageAsync(hint, command.Self, cancellationToken);
            return;
        }

        var response = await _bot.SendPhoto(
            command.Message.Chat,
            new InputFileStream(new MemoryStream(sticker.Content), sticker.FileName),
            replyParameters: new()
            {
                MessageId = command.Message.MessageId
            },
            cancellationToken: cancellationToken);

        await _storage.StoreMessageAsync(response, command.Self, cancellationToken);
    }

    private sealed record StickerImage(byte[] Content, string FileName);
}

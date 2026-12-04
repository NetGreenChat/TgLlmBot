using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types.Enums;
using TgLlmBot.CommandDispatcher.Abstractions;
using TgLlmBot.Commands.Shared.Replies;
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

    private readonly ITelegramCommandResponder _responder;

    public SendStickerCommandHandler(ITelegramCommandResponder responder)
    {
        ArgumentNullException.ThrowIfNull(responder);
        _responder = responder;
    }

    /// <summary>
    ///     Названия доступных стикеров по алфавиту.
    /// </summary>
    public static IReadOnlyList<string> StickerNames { get; } = Stickers.Keys.Order(StringComparer.Ordinal).ToArray();

    /// <summary>
    ///     Названия доступных стикеров через запятую.
    /// </summary>
    public static string AvailableStickerNames { get; } = string.Join(", ", StickerNames);

    /// <summary>
    ///     Есть ли стикер с таким названием: целиком, без учёта регистра и пробелов по краям.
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
            await _responder.ReplyAsync(
                command.Message,
                $"Стикер отсутствует. Доступные стикеры: {AvailableStickerNames}",
                ParseMode.None,
                cancellationToken);
            return;
        }

        await _responder.ReplyWithPhotoAsync(
            command.Message,
            sticker.Content,
            sticker.FileName,
            null,
            ParseMode.None,
            cancellationToken);
    }

    private sealed record StickerImage(byte[] Content, string FileName);
}

using System.Globalization;
using System.Text;

namespace TgLlmBot.Tests.Markdown;

/// <summary>
///     Тип сущности, которую Telegram извлекает из MarkdownV2 (как в tdlib).
/// </summary>
internal enum TelegramParsedEntityType
{
    Bold,
    Italic,
    Underline,
    Strikethrough,
    Spoiler,
    Code,
    Pre,
    PreCode,
    TextUrl,
    CustomEmoji,
    BlockQuote,
    ExpandableBlockQuote,

    /// <summary>
    ///     Не сущность: перевод строки или продолжение цитаты (как <c>MessageEntity::Type::Size</c> в tdlib).
    /// </summary>
    Size
}

/// <summary>
///     Сущность, которую Telegram извлёк бы из текста.
/// </summary>
internal sealed record TelegramParsedEntity(TelegramParsedEntityType Type, int Offset, int Length, string? Argument);

/// <summary>
///     Результат разбора MarkdownV2.
/// </summary>
internal sealed class TelegramParseResult
{
    public bool Ok { get; set; }

    public string? Error { get; set; }

    /// <summary>
    ///     Видимый текст сообщения после разбора.
    /// </summary>
    public string Text { get; set; } = string.Empty;

    public List<TelegramParsedEntity> Entities { get; } = [];
}

/// <summary>
///     Порт <c>parse_markdown_v2</c> из tdlib (td/telegram/MessageEntity.cpp): так Telegram разбирает текст с parse_mode=MarkdownV2.
///     Работает с байтами UTF-8, как оригинал (std::string, text[size()] == '\0'). Сверх разбора
///     <see cref="Validate" /> проверяет то, что Bot API проверяет после него: пустой текст и лимит 4096 символов.
/// </summary>
internal static class TelegramMarkdownV2
{
    private const string AllReserved = "_*[]()~`>#+-=|{}.!\n";

    /// <summary>
    ///     Полная проверка того, что сделал бы Bot API с sendMessage(text, parse_mode=MarkdownV2).
    /// </summary>
    public static TelegramParseResult Validate(string message)
    {
        if (HasLoneSurrogate(message))
        {
            return new()
            {
                Ok = false,
                Error = "Text must be encoded in UTF-8 (lone surrogate)"
            };
        }

        var result = Parse(message);
        if (!result.Ok)
        {
            return result;
        }

        // fix_formatted_text в tdlib: '\r' удаляется, текст обрезается по краям; пустой - "message text is empty"
        var visible = result.Text.Replace("\r", string.Empty, StringComparison.Ordinal).Trim();
        if (visible.Length == 0)
        {
            result.Ok = false;
            result.Error = "Bad Request: message text is empty";
            return result;
        }

        if (visible.Length > 4096)
        {
            result.Ok = false;
            result.Error = string.Create(CultureInfo.InvariantCulture, $"Bad Request: message is too long ({visible.Length} UTF-16 units after parsing)");
        }

        return result;
    }

    /// <summary>
    ///     Разбор MarkdownV2 по алгоритму tdlib.
    /// </summary>
    public static TelegramParseResult Parse(string input)
    {
        var parseResult = new TelegramParseResult();
        var source = Encoding.UTF8.GetBytes(input);
        var n = source.Length;
        var text = new byte[n + 8];
        Array.Copy(source, text, n);
        var result = new List<byte>(n);
        var utf16Offset = 0;
        var nested = new List<EntityInfo>();
        var haveBlockquote = false;
        var canStartBlockquote = true;

        for (var i = 0; i < n; i++)
        {
            var c = text[i];
            if (c == '\\' && IsAsciiPrintable(text[i + 1]))
            {
                i++;
                utf16Offset += 1;
                result.Add(text[i]);
                if (text[i] != '\r')
                {
                    canStartBlockquote = text[i] == '\n';
                }

                continue;
            }

            var reserved = AllReserved;
            if (nested.Count > 0 && nested[^1].Type is TelegramParsedEntityType.Code or TelegramParsedEntityType.Pre or TelegramParsedEntityType.PreCode)
            {
                reserved = "`";
            }

            if (c >= 0x80 || c == 0 || !reserved.AsSpan().Contains((char) c))
            {
                if ((c & 0xC0) != 0x80)
                {
                    utf16Offset += 1 + (c >= 0xF0 ? 1 : 0);
                    if (c != '\r')
                    {
                        canStartBlockquote = false;
                    }
                }

                result.Add(c);
                continue;
            }

            bool isEnd;
            if (nested.Count == 0)
            {
                isEnd = false;
            }
            else if (haveBlockquote && c == '\n' && (i + 1 == n || text[i + 1] != '>'))
            {
                isEnd = true;
            }
            else
            {
                isEnd = nested[^1].Type switch
                {
                    TelegramParsedEntityType.Bold => c == '*',
                    TelegramParsedEntityType.Italic => c == '_' && text[i + 1] != '_',
                    TelegramParsedEntityType.Code => c == '`',
                    TelegramParsedEntityType.Pre or TelegramParsedEntityType.PreCode => c == '`' && text[i + 1] == '`' && text[i + 2] == '`',
                    TelegramParsedEntityType.TextUrl => c == ']',
                    TelegramParsedEntityType.Underline => c == '_' && text[i + 1] == '_',
                    TelegramParsedEntityType.Strikethrough => c == '~',
                    TelegramParsedEntityType.Spoiler => c == '|' && text[i + 1] == '|',
                    TelegramParsedEntityType.CustomEmoji => c == ']',
                    TelegramParsedEntityType.BlockQuote => false,
                    _ => throw new InvalidOperationException("unreachable")
                };
            }

            if (!isEnd)
            {
                TelegramParsedEntityType type;
                var argument = string.Empty;
                var entityByteOffset = i;
                switch ((char) c)
                {
                    case '_':
                        if (text[i + 1] == '_')
                        {
                            type = TelegramParsedEntityType.Underline;
                            i++;
                        }
                        else
                        {
                            type = TelegramParsedEntityType.Italic;
                        }

                        break;
                    case '*':
                        type = TelegramParsedEntityType.Bold;
                        break;
                    case '~':
                        type = TelegramParsedEntityType.Strikethrough;
                        break;
                    case '|':
                        if (text[i + 1] != '|')
                        {
                            return Fail(parseResult, ReservedCharacterError('|', i));
                        }

                        i++;
                        type = TelegramParsedEntityType.Spoiler;
                        break;
                    case '[':
                        type = TelegramParsedEntityType.TextUrl;
                        break;
                    case '`':
                        if (text[i + 1] == '`' && text[i + 2] == '`')
                        {
                            i += 3;
                            type = TelegramParsedEntityType.Pre;
                            var languageEnd = i;
                            while (!IsSpace(text[languageEnd]) && text[languageEnd] != '`')
                            {
                                languageEnd++;
                            }

                            if (i != languageEnd && languageEnd < n && text[languageEnd] != '`')
                            {
                                type = TelegramParsedEntityType.PreCode;
                                argument = Encoding.UTF8.GetString(text, i, languageEnd - i);
                                i = languageEnd;
                            }

                            if (text[i] == '\n' || text[i] == '\r')
                            {
                                if ((text[i + 1] == '\n' || text[i + 1] == '\r') && text[i] != text[i + 1])
                                {
                                    i += 2;
                                }
                                else
                                {
                                    i++;
                                }
                            }

                            i--;
                        }
                        else
                        {
                            type = TelegramParsedEntityType.Code;
                        }

                        break;
                    case '!':
                        if (text[i + 1] != '[')
                        {
                            return Fail(parseResult, ReservedCharacterError('!', i));
                        }

                        i++;
                        type = TelegramParsedEntityType.CustomEmoji;
                        break;
                    case '\n':
                        utf16Offset += 1;
                        result.Add((byte) '\n');
                        canStartBlockquote = true;
                        type = TelegramParsedEntityType.Size;
                        break;
                    case '>':
                        if (!canStartBlockquote)
                        {
                            return Fail(parseResult, ReservedCharacterError('>', i));
                        }

                        if (haveBlockquote)
                        {
                            type = TelegramParsedEntityType.Size;
                        }
                        else
                        {
                            type = TelegramParsedEntityType.BlockQuote;
                            haveBlockquote = true;
                        }

                        break;
                    default:
                        return Fail(parseResult, ReservedCharacterError((char) c, i));
                }

                if (type == TelegramParsedEntityType.Size)
                {
                    continue;
                }

                nested.Add(new(type, argument, utf16Offset, entityByteOffset, result.Count));
            }
            else
            {
                var type = nested[^1].Type;
                if (c == '\n' && type != TelegramParsedEntityType.BlockQuote)
                {
                    var spoilerAtLineEnd = type == TelegramParsedEntityType.Spoiler
                                           && (nested[^1].EntityByteOffset == i - 2 || (nested[^1].EntityByteOffset == i - 3 && result.Count != 0 && result[^1] == '\r'));
                    if (!spoilerAtLineEnd)
                    {
                        return Fail(parseResult, EntityEndError(nested[^1]));
                    }

                    nested.RemoveAt(nested.Count - 1);
                    type = nested[^1].Type;
                    if (type != TelegramParsedEntityType.BlockQuote)
                    {
                        return Fail(parseResult, EntityEndError(nested[^1]));
                    }

                    type = TelegramParsedEntityType.ExpandableBlockQuote;
                }

                var argument = nested[^1].Argument;
                var skipEntity = utf16Offset == nested[^1].EntityOffset;
                switch (type)
                {
                    case TelegramParsedEntityType.Bold:
                    case TelegramParsedEntityType.Italic:
                    case TelegramParsedEntityType.Code:
                    case TelegramParsedEntityType.Strikethrough:
                        break;
                    case TelegramParsedEntityType.Underline:
                    case TelegramParsedEntityType.Spoiler:
                        i++;
                        break;
                    case TelegramParsedEntityType.Pre:
                    case TelegramParsedEntityType.PreCode:
                        i += 2;
                        break;
                    case TelegramParsedEntityType.TextUrl:
                    {
                        var url = new List<byte>();
                        if (text[i + 1] != '(')
                        {
                            url.AddRange(result.Skip(nested[^1].EntityBeginPosition));
                        }
                        else
                        {
                            i += 2;
                            var urlBeginPosition = i;
                            while (i < n && text[i] != ')')
                            {
                                if (text[i] == '\\' && IsAsciiPrintable(text[i + 1]))
                                {
                                    url.Add(text[i + 1]);
                                    i += 2;
                                    continue;
                                }

                                url.Add(text[i++]);
                            }

                            if (text[i] != ')')
                            {
                                return Fail(parseResult, string.Create(CultureInfo.InvariantCulture, $"Can't find end of a URL at byte offset {urlBeginPosition}"));
                            }
                        }

                        var checkedUrl = CheckLink(Encoding.UTF8.GetString(url.ToArray()));
                        if (checkedUrl.Length == 0)
                        {
                            skipEntity = true;
                        }
                        else
                        {
                            argument = checkedUrl;
                        }

                        break;
                    }
                    case TelegramParsedEntityType.CustomEmoji:
                    {
                        if (text[i + 1] != '(')
                        {
                            return Fail(parseResult, "The entity must contain a tg://emoji or tg://time URL");
                        }

                        i += 2;
                        var url = new List<byte>();
                        var urlBeginPosition = i;
                        while (i < n && text[i] != ')')
                        {
                            if (text[i] == '\\' && IsAsciiPrintable(text[i + 1]))
                            {
                                url.Add(text[i + 1]);
                                i += 2;
                                continue;
                            }

                            url.Add(text[i++]);
                        }

                        if (text[i] != ')')
                        {
                            return Fail(parseResult, string.Create(CultureInfo.InvariantCulture, $"Can't find end of a URL at byte offset {urlBeginPosition}"));
                        }

                        var emojiUrl = Encoding.UTF8.GetString(url.ToArray());
                        if (!emojiUrl.StartsWith("tg://emoji?id=", StringComparison.OrdinalIgnoreCase) && !emojiUrl.StartsWith("tg://time?", StringComparison.OrdinalIgnoreCase))
                        {
                            return Fail(parseResult, "Invalid tg://emoji or tg://time URL specified");
                        }

                        argument = emojiUrl;
                        break;
                    }
                    case TelegramParsedEntityType.BlockQuote:
                    case TelegramParsedEntityType.ExpandableBlockQuote:
                        haveBlockquote = false;
                        result.Add(text[i]);
                        canStartBlockquote = true;
                        utf16Offset += 1;
                        skipEntity = false;
                        break;
                    default:
                        throw new InvalidOperationException("unreachable");
                }

                if (!skipEntity)
                {
                    var entityOffset = nested[^1].EntityOffset;
                    parseResult.Entities.Add(new(type, entityOffset, utf16Offset - entityOffset, argument.Length == 0 ? null : argument));
                }

                nested.RemoveAt(nested.Count - 1);
            }
        }

        if (haveBlockquote)
        {
            var type = TelegramParsedEntityType.BlockQuote;
            if (nested[^1].Type == TelegramParsedEntityType.Spoiler && nested[^1].EntityByteOffset == n - 2)
            {
                nested.RemoveAt(nested.Count - 1);
                type = TelegramParsedEntityType.ExpandableBlockQuote;
            }

            if (nested[^1].Type == TelegramParsedEntityType.BlockQuote)
            {
                var entityOffset = nested[^1].EntityOffset;
                var length = utf16Offset - entityOffset;
                if (length != 0)
                {
                    parseResult.Entities.Add(new(type, entityOffset, length, null));
                }

                nested.RemoveAt(nested.Count - 1);
            }
        }

        if (nested.Count > 0)
        {
            return Fail(parseResult, EntityEndError(nested[^1]));
        }

        parseResult.Ok = true;
        parseResult.Text = Encoding.UTF8.GetString(result.ToArray());
        return parseResult;
    }

    /// <summary>
    ///     Есть ли в строке одиночная половина суррогатной пары (такой текст - не UTF-8, Telegram его не примет).
    /// </summary>
    public static bool HasLoneSurrogate(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    i++;
                    continue;
                }

                return true;
            }

            if (char.IsLowSurrogate(text[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAsciiPrintable(byte c)
    {
        return c is > 0 and <= 126;
    }

    private static bool IsSpace(byte c)
    {
        return c is (byte) ' ' or (byte) '\t' or (byte) '\r' or (byte) '\n' or 0 or (byte) '\v';
    }

    private static string ReservedCharacterError(char c, int byteOffset)
    {
        return string.Create(CultureInfo.InvariantCulture, $"Character '{c}' is reserved and must be escaped with the preceding '\\' (byte offset {byteOffset})");
    }

    private static string EntityEndError(EntityInfo entity)
    {
        return string.Create(CultureInfo.InvariantCulture, $"Can't find end of {entity.Type} entity at byte offset {entity.EntityByteOffset}");
    }

    /// <summary>
    ///     Упрощённый LinkManager::get_checked_link: пустая или явно плохая ссылка - сущность пропускается (это не ошибка).
    /// </summary>
    private static string CheckLink(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Contains(' ', StringComparison.Ordinal) || url.Contains('\n', StringComparison.Ordinal) || url[0] is '/' or '#')
        {
            return string.Empty;
        }

        return url;
    }

    private static TelegramParseResult Fail(TelegramParseResult result, string error)
    {
        result.Ok = false;
        result.Error = error;
        return result;
    }

    private sealed record EntityInfo(TelegramParsedEntityType Type, string Argument, int EntityOffset, int EntityByteOffset, int EntityBeginPosition);
}

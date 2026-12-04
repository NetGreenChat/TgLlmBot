namespace TgLlmBot.Tests.Markdown;

/// <summary>
///     Порт того, что tdlib делает с сущностями после разбора MarkdownV2 (td/telegram/MessageEntity.cpp): <c>fix_entities</c>
///     приводит их к допустимому виду, <c>get_input_message_entities</c> отправляет на сервер не больше 100 штук.
/// </summary>
/// <remarks>
///     Отсюда видно то, чего не видно по одному разбору: код внутри ссылки съедает ссылку, спойлер на коде снимается
///     (код не может быть частью другой сущности, кроме цитаты), жирный и прочие разрезаемые стили режутся на куски,
///     а сверх 100 сущностей сервер ничего не получает. Перенесены только типы, которые бывают в MarkdownV2.
/// </remarks>
internal static class TelegramSentEntities
{
    /// <summary>
    ///     Сколько сущностей сохраняется в сообщении (MAX_USER_ENTITY_COUNT): остальные tdlib молча отбрасывает.
    /// </summary>
    public const int MaxCount = 100;

    private static readonly TelegramParsedEntityType[] SplittableTypes =
    [
        TelegramParsedEntityType.Bold, TelegramParsedEntityType.Italic, TelegramParsedEntityType.Underline, TelegramParsedEntityType.Strikethrough,
        TelegramParsedEntityType.Spoiler
    ];

    private static readonly int SplittableMask = MaskOf(SplittableTypes);
    private static readonly int BlockquoteMask = MaskOf(TelegramParsedEntityType.BlockQuote, TelegramParsedEntityType.ExpandableBlockQuote);
    private static readonly int ContinuousMask = MaskOf(TelegramParsedEntityType.TextUrl, TelegramParsedEntityType.CustomEmoji);

    /// <summary>
    ///     Сущности после <c>fix_entities</c> - такими их увидит получатель (если их не больше <see cref="MaxCount" />).
    /// </summary>
    public static List<TelegramParsedEntity> Fix(IEnumerable<TelegramParsedEntity> parsed)
    {
        // remove_empty_entities
        var entities = parsed.Where(static entity => entity.Length > 0 && (entity.Type != TelegramParsedEntityType.TextUrl || !string.IsNullOrEmpty(entity.Argument))).ToList();
        Sort(entities);
        if (AreValid(entities))
        {
            return entities;
        }

        var continuous = new List<TelegramParsedEntity>();
        var blockquotes = new List<TelegramParsedEntity>();
        var splittable = new List<TelegramParsedEntity>();
        foreach (var entity in entities)
        {
            if (IsSplittable(entity.Type))
            {
                splittable.Add(entity);
            }
            else if (IsBlockquote(entity.Type))
            {
                blockquotes.Add(entity);
            }
            else
            {
                continuous.Add(entity);
            }
        }

        RemoveIntersecting(continuous);
        if (blockquotes.Count > 0)
        {
            RemoveIntersecting(blockquotes);
            RemoveIntersectingBlockquote(continuous, blockquotes);
            continuous.AddRange(blockquotes);
            Sort(continuous);
        }

        if (splittable.Count == 0)
        {
            return continuous;
        }

        SplitEntities(splittable, continuous);
        if (continuous.Count == 0)
        {
            return splittable;
        }

        continuous.AddRange(splittable);
        Sort(continuous);
        return continuous;
    }

    /// <summary>
    ///     Сколько сущностей <c>get_input_message_entities</c> отправил бы на сервер, если бы не лимит <see cref="MaxCount" />:
    ///     сначала все неразрезаемые, потом разрезаемые - заново склеенные и разрезанные без оглядки на остальные.
    /// </summary>
    public static int Count(IEnumerable<TelegramParsedEntity> parsed)
    {
        var count = 0;
        var splittable = new List<TelegramParsedEntity>();
        foreach (var entity in Fix(parsed))
        {
            if (IsSplittable(entity.Type))
            {
                splittable.Add(entity);
            }
            else if (entity.Type != TelegramParsedEntityType.CustomEmoji)
            {
                count++;
            }
        }

        SplitEntities(splittable, []);
        return count + splittable.Count;
    }

    private static int End(TelegramParsedEntity entity)
    {
        return entity.Offset + entity.Length;
    }

    private static int MaskOf(params TelegramParsedEntityType[] types)
    {
        return types.Aggregate(0, static (mask, type) => mask | MaskOf(type));
    }

    private static int MaskOf(TelegramParsedEntityType type)
    {
        return 1 << (int) type;
    }

    private static bool IsSplittable(TelegramParsedEntityType type)
    {
        return (MaskOf(type) & SplittableMask) != 0;
    }

    private static bool IsBlockquote(TelegramParsedEntityType type)
    {
        return (MaskOf(type) & BlockquoteMask) != 0;
    }

    private static bool IsContinuous(TelegramParsedEntityType type)
    {
        return (MaskOf(type) & ContinuousMask) != 0;
    }

    private static bool IsPre(TelegramParsedEntityType type)
    {
        return type is TelegramParsedEntityType.Code or TelegramParsedEntityType.Pre or TelegramParsedEntityType.PreCode;
    }

    private static int GetSplittableIndex(TelegramParsedEntityType type)
    {
        return Array.IndexOf(SplittableTypes, type);
    }

    /// <summary>
    ///     MessageEntity::get_type_priority.
    /// </summary>
    private static int GetPriority(TelegramParsedEntityType type)
    {
        return type switch
        {
            TelegramParsedEntityType.Bold => 90,
            TelegramParsedEntityType.Italic => 91,
            TelegramParsedEntityType.Code => 20,
            TelegramParsedEntityType.Pre => 11,
            TelegramParsedEntityType.PreCode => 10,
            TelegramParsedEntityType.TextUrl => 49,
            TelegramParsedEntityType.Underline => 92,
            TelegramParsedEntityType.Strikethrough => 93,
            TelegramParsedEntityType.BlockQuote => 0,
            TelegramParsedEntityType.Spoiler => 94,
            TelegramParsedEntityType.CustomEmoji => 99,
            TelegramParsedEntityType.ExpandableBlockQuote => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
        };
    }

    /// <summary>
    ///     MessageEntity::operator&lt;: по началу, при равном - длинная раньше, при равной длине - по приоритету типа.
    /// </summary>
    private static void Sort(List<TelegramParsedEntity> entities)
    {
        entities.Sort(static (left, right) =>
        {
            if (left.Offset != right.Offset)
            {
                return left.Offset.CompareTo(right.Offset);
            }

            if (left.Length != right.Length)
            {
                return right.Length.CompareTo(left.Length);
            }

            return GetPriority(left.Type).CompareTo(GetPriority(right.Type));
        });
    }

    /// <summary>
    ///     are_entities_valid: можно ли оставить сущности как есть.
    /// </summary>
    private static bool AreValid(List<TelegramParsedEntity> entities)
    {
        var endPositions = Enumerable.Repeat(-1, SplittableTypes.Length).ToArray();
        var stack = new List<TelegramParsedEntity>();
        var nestedMask = 0;
        foreach (var entity in entities)
        {
            while (stack.Count > 0 && entity.Offset >= End(stack[^1]))
            {
                nestedMask -= MaskOf(stack[^1].Type);
                stack.RemoveAt(stack.Count - 1);
            }

            if (stack.Count > 0)
            {
                var invalid = End(entity) > End(stack[^1])
                              || (nestedMask & MaskOf(entity.Type)) != 0
                              || IsPre(stack[^1].Type)
                              || (IsPre(entity.Type) && (nestedMask & ~BlockquoteMask) != 0)
                              || ((IsContinuous(entity.Type) || IsBlockquote(entity.Type)) && (nestedMask & ContinuousMask) != 0)
                              || (IsBlockquote(entity.Type) && (nestedMask & BlockquoteMask) != 0)
                              || (nestedMask & SplittableMask) != 0;
                if (invalid)
                {
                    return false;
                }
            }

            if (IsSplittable(entity.Type))
            {
                var index = GetSplittableIndex(entity.Type);
                if (endPositions[index] >= entity.Offset)
                {
                    return false;
                }

                endPositions[index] = End(entity);
            }

            stack.Add(entity);
            nestedMask += MaskOf(entity.Type);
        }

        return true;
    }

    /// <summary>
    ///     remove_intersecting_entities: остаются только непересекающиеся (вложенные тоже выбрасываются).
    /// </summary>
    private static void RemoveIntersecting(List<TelegramParsedEntity> entities)
    {
        var lastEnd = 0;
        var kept = new List<TelegramParsedEntity>();
        foreach (var entity in entities)
        {
            if (entity.Offset >= lastEnd)
            {
                lastEnd = End(entity);
                kept.Add(entity);
            }
        }

        entities.Clear();
        entities.AddRange(kept);
    }

    /// <summary>
    ///     remove_entities_intersecting_blockquote: цитата может содержать сущность, но не пересекаться с ней иначе.
    /// </summary>
    private static void RemoveIntersectingBlockquote(List<TelegramParsedEntity> entities, List<TelegramParsedEntity> blockquotes)
    {
        var quote = 0;
        var kept = new List<TelegramParsedEntity>();
        foreach (var entity in entities)
        {
            while (quote < blockquotes.Count && (!IsBlockquote(blockquotes[quote].Type) || End(blockquotes[quote]) <= entity.Offset))
            {
                quote++;
            }

            if (quote < blockquotes.Count
                && (End(blockquotes[quote]) < End(entity) || (entity.Offset < blockquotes[quote].Offset && blockquotes[quote].Offset < End(entity))))
            {
                continue;
            }

            kept.Add(entity);
        }

        entities.Clear();
        entities.AddRange(kept);
    }

    /// <summary>
    ///     split_entities: разрезаемые сущности режутся по границам остальных (внутри кода - выбрасываются), соседние
    ///     и пересекающиеся куски одного стиля склеиваются, а там, где начинается кусок другого стиля, режется каждый
    ///     уже идущий.
    /// </summary>
    private static void SplitEntities(List<TelegramParsedEntity> entities, List<TelegramParsedEntity> others)
    {
        var beginPositions = new int[SplittableTypes.Length];
        var endPositions = new int[SplittableTypes.Length];
        var next = 0;
        var result = new List<TelegramParsedEntity>();

        void Flush(int offset)
        {
            foreach (var type in SplittableTypes)
            {
                var index = GetSplittableIndex(type);
                if (endPositions[index] == 0 || beginPositions[index] >= offset)
                {
                    continue;
                }

                if (endPositions[index] <= offset)
                {
                    result.Add(new(type, beginPositions[index], endPositions[index] - beginPositions[index], null));
                    beginPositions[index] = 0;
                    endPositions[index] = 0;
                }
                else
                {
                    result.Add(new(type, beginPositions[index], offset - beginPositions[index], null));
                    beginPositions[index] = offset;
                }
            }
        }

        void AddEntities(int endOffset)
        {
            for (; next < entities.Count && entities[next].Offset < endOffset; next++)
            {
                var entity = entities[next];
                var index = GetSplittableIndex(entity.Type);
                if (entity.Offset <= endPositions[index] && endPositions[index] != 0)
                {
                    endPositions[index] = Math.Max(endPositions[index], End(entity));
                }
                else
                {
                    Flush(entity.Offset);
                    beginPositions[index] = entity.Offset;
                    endPositions[index] = End(entity);
                }
            }

            Flush(endOffset);
        }

        var stack = new List<TelegramParsedEntity>();

        void AddOffset(int offset)
        {
            while (stack.Count > 0 && offset >= End(stack[^1]))
            {
                var oldCount = result.Count;
                AddEntities(End(stack[^1]));
                if (IsPre(stack[^1].Type))
                {
                    result.RemoveRange(oldCount, result.Count - oldCount);
                }

                stack.RemoveAt(stack.Count - 1);
            }

            AddEntities(offset);
        }

        foreach (var other in others)
        {
            AddOffset(other.Offset);
            stack.Add(other);
        }

        AddOffset(int.MaxValue);
        entities.Clear();
        entities.AddRange(result);
        Sort(entities);
    }
}

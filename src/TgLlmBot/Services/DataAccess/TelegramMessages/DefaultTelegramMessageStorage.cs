using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Telegram.Bot.Types;
using TgLlmBot.DataAccess;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Llm;
using TgLlmBot.Services.Media;
using TgLlmBot.Utils;

namespace TgLlmBot.Services.DataAccess.TelegramMessages;

public class DefaultTelegramMessageStorage : ITelegramMessageStorage
{
    /// <summary>
    ///     Суммарный бюджет истории в символах. Описания вложений уезжают в контекст вместе
    ///     с сообщениями и точно так же его съедают, поэтому считаются наравне с текстом.
    /// </summary>
    private const int ContextLengthBudget = 30000;

    private const int ContextMessagesLimit = 200;

    /// <summary>
    ///     Сколько недообработанных сообщений забирать за один проход подчистки.
    /// </summary>
    private const int UnfinishedMediaRecoveryLimit = 500;

    /// <summary>
    ///     Список колонок истории чата - один и тот же для всех запросов, читающих сообщения целиком.
    ///     EF требует, чтобы в выборке присутствовали все замапленные колонки сущности.
    /// </summary>
    private const string ChatMessageColumns = $"""
                                               "{nameof(DbChatMessage.Id)}",
                                                   "{nameof(DbChatMessage.MessageId)}",
                                                   "{nameof(DbChatMessage.EphemeralMessageId)}",
                                                   "{nameof(DbChatMessage.EphemeralReceiverUserId)}",
                                                   "{nameof(DbChatMessage.EditDate)}",
                                                   "{nameof(DbChatMessage.ChatId)}",
                                                   "{nameof(DbChatMessage.MessageThreadId)}",
                                                   "{nameof(DbChatMessage.ReplyToMessageId)}",
                                                   "{nameof(DbChatMessage.ReplyToQuoteText)}",
                                                   "{nameof(DbChatMessage.Date)}",
                                                   "{nameof(DbChatMessage.FromUserId)}",
                                                   "{nameof(DbChatMessage.FromUsername)}",
                                                   "{nameof(DbChatMessage.FromFirstName)}",
                                                   "{nameof(DbChatMessage.FromLastName)}",
                                                   "{nameof(DbChatMessage.Text)}",
                                                   "{nameof(DbChatMessage.Caption)}",
                                                   "{nameof(DbChatMessage.IsLlmReplyToMessage)}",
                                                   "{nameof(DbChatMessage.MediaGroupId)}",
                                                   "{nameof(DbChatMessage.CustomPromptScope)}",
                                                   "{nameof(DbChatMessage.CustomPromptUserId)}"
                                               """;

    private readonly IServiceScopeFactory _serviceScopeFactory;

    public DefaultTelegramMessageStorage(IServiceScopeFactory serviceScopeFactory)
    {
        ArgumentNullException.ThrowIfNull(serviceScopeFactory);
        _serviceScopeFactory = serviceScopeFactory;
    }

    public Task<DbChatMessage> StoreMessageAsync(Message message, User self, CancellationToken cancellationToken)
    {
        return StoreMessageAsync(message, self, AppliedCustomPrompt.None, cancellationToken);
    }

    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    public async Task<DbChatMessage> StoreMessageAsync(
        Message message,
        User self,
        AppliedCustomPrompt customPrompt,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            await using (var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken))
            {
                var incoming = CreateDbChatMessage(message, self, customPrompt);
                DbChatMessage? existing = null;
                if (!incoming.IsEphemeral)
                {
                    var chatId = incoming.ChatId;
                    var messageId = incoming.MessageId;
                    existing = await dbContext.ChatHistory
                        .Include(x => x.Media)
                        .Where(x => x.ChatId == chatId && x.MessageId == messageId && x.MessageId != 0)
                        .FirstOrDefaultAsync(cancellationToken);
                }

                if (existing is null)
                {
                    // Вложения уезжают в базу вместе с сообщением: внешний ключ EF проставит сам
                    dbContext.ChatHistory.Add(incoming);
                    await dbContext.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return incoming;
                }

                // Правка или повторная доставка: одна строка на сообщение чата
                ApplyUpdate(existing, incoming);
                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return existing;
            }
        }
    }

    public Task<DbChatMessage[]> SelectContextMessagesAsync(Message message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        return SelectContextMessagesCoreAsync(message.Chat.Id, message.MessageId, message.Date, cancellationToken);
    }

    public Task<DbChatMessage[]> SelectContextMessagesBeforeAsync(
        long chatId,
        int messageId,
        DateTime date,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return SelectContextMessagesCoreAsync(chatId, messageId, date, cancellationToken);
    }

    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    public async Task<DbChatMessage[]> SelectThreadMessagesAsync(
        long chatId,
        int threadId,
        int beforeMessageId,
        int limit,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (limit <= 0 || threadId <= 0)
        {
            return [];
        }

        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            var rows = await dbContext.ChatHistory
                .AsNoTracking()
                .Include(x => x.Media.OrderBy(m => m.Order))
                .Where(x => x.ChatId == chatId
                            && x.MessageId != 0
                            && x.MessageId < beforeMessageId
                            && (x.MessageThreadId == threadId || x.MessageId == threadId))
                // Выгнанных участников в историю не пускаем - и в ветки тоже
                .Where(x => !dbContext.KickedUsers.Any(k => k.ChatId == x.ChatId && k.UserId == x.FromUserId))
                .OrderByDescending(x => x.MessageId)
                .Take(limit)
                .ToListAsync(cancellationToken);
            return rows.OrderBy(x => x.Date).ThenBy(x => x.MessageId).ToArray();
        }
    }

    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    public async Task<DbChatMessage?> SelectMessageAsync(long chatId, int messageId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (messageId == 0)
        {
            // Эфемерные сообщения по MessageId не различить - их ищут по идентификатору строки
            return null;
        }

        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            return await dbContext.ChatHistory
                .AsNoTracking()
                .Include(x => x.Media.OrderBy(m => m.Order))
                .Where(x => x.ChatId == chatId && x.MessageId == messageId && x.MessageId != 0)
                .FirstOrDefaultAsync(cancellationToken);
        }
    }

    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    public async Task<DbChatMessage?> SelectMessageByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            return await dbContext.ChatHistory
                .AsNoTracking()
                .Include(x => x.Media.OrderBy(m => m.Order))
                .Where(x => x.Id == id)
                .FirstOrDefaultAsync(cancellationToken);
        }
    }

    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    public async Task<DbChatMessage[]> SelectMessagesAsync(long chatId, IReadOnlyCollection<int> messageIds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(messageIds);
        var ids = messageIds.Where(static x => x != 0).Distinct().ToArray();
        if (ids.Length is 0)
        {
            return [];
        }

        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            var rows = await dbContext.ChatHistory
                .AsNoTracking()
                .Include(x => x.Media.OrderBy(m => m.Order))
                .Where(x => x.ChatId == chatId && x.MessageId != 0 && ids.Contains(x.MessageId))
                // Выгнанных участников в историю не пускаем - и в цитаты тоже
                .Where(x => !dbContext.KickedUsers.Any(k => k.ChatId == x.ChatId && k.UserId == x.FromUserId))
                .ToListAsync(cancellationToken);
            return rows
                .OrderBy(x => x.Date)
                .ThenBy(x => x.MessageId)
                .ToArray();
        }
    }

    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    public async Task<DbChatMessage[]> SelectMediaGroupMessagesAsync(long chatId, string mediaGroupId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(mediaGroupId))
        {
            return [];
        }

        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            var parts = await dbContext.ChatHistory
                .AsNoTracking()
                .Include(x => x.Media.OrderBy(m => m.Order))
                .Where(x => x.ChatId == chatId && x.MediaGroupId == mediaGroupId)
                .OrderBy(x => x.MessageId)
                .ToListAsync(cancellationToken);
            return parts.ToArray();
        }
    }

    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    public async Task<DbChatMessage[]> SelectMessagesWithUnfinishedMediaAsync(
        IReadOnlyCollection<long> chatIds,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(chatIds);
        var allowedChatIds = chatIds.Distinct().ToArray();
        if (allowedChatIds.Length is 0)
        {
            return [];
        }

        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            var unfinished = await dbContext.ChatHistory
                .AsNoTracking()
                .Include(x => x.Media.OrderBy(m => m.Order))
                .Where(x => allowedChatIds.Contains(x.ChatId))
                .Where(x => x.Media.Any(m => m.Status == DbMediaRecognitionStatus.Pending))
                .OrderByDescending(x => x.Date)
                .Take(UnfinishedMediaRecoveryLimit)
                .ToListAsync(cancellationToken);
            return unfinished.OrderBy(x => x.Date).ToArray();
        }
    }

    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    public async Task<int> RegisterMediaAttemptAsync(Guid mediaId, CancellationToken cancellationToken)
    {
        const string sql = $"""
                            UPDATE "{nameof(BotDbContext.ChatMessageMedia)}"
                            SET "{nameof(DbChatMessageMedia.Attempts)}" = "{nameof(DbChatMessageMedia.Attempts)}" + 1
                            WHERE "{nameof(DbChatMessageMedia.Id)}" = @{nameof(DbChatMessageMedia.Id)}
                            RETURNING "{nameof(DbChatMessageMedia.Attempts)}" AS "Value";
                            """;
        cancellationToken.ThrowIfCancellationRequested();
        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            var attempts = await dbContext.Database
                .SqlQueryRaw<int>(sql, new NpgsqlParameter($"{nameof(DbChatMessageMedia.Id)}", mediaId))
                .ToListAsync(cancellationToken);
            // Вложение могли удалить вместе со старой историей - тогда и описывать нечего
            return attempts.Count is 0 ? int.MaxValue : attempts[0];
        }
    }

    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    public async Task UpdateMediaAsync(DbChatMessageMedia[] media, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(media);
        if (media.Length is 0)
        {
            return;
        }

        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            foreach (var item in media)
            {
                var mediaId = item.Id;
                var status = item.Status;
                var shortDescription = item.ShortDescription is null
                    ? null
                    : SurrogatePairSanitizer.SanitizeInvalidUtf16(item.ShortDescription);
                // Точечное обновление вместо загрузки сущности: остальные поля вложения
                // с момента вставки не менялись и перезаписывать их незачем
                await dbContext.ChatMessageMedia
                    .Where(x => x.Id == mediaId)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(x => x.ShortDescription, shortDescription)
                            .SetProperty(x => x.Status, status),
                        cancellationToken);
            }
        }
    }

    /// <summary>
    ///     Единая выборка истории по общему правилу (200 сообщений или 30 000 символов бюджета):
    ///     все сообщения чата, отправленные раньше целевого, в порядке убывания даты.
    /// </summary>
    /// <remarks>
    ///     Бюджет длины считается по тексту, подписи и сжатым описаниям вложений. Описание вложения
    ///     уезжает в контекст вместе с сообщением, поэтому считается наравне с текстом. Длину
    ///     описания приводим к нулю до LEAST, а не после: LEAST в Postgres игнорирует NULL, и ещё
    ///     не описанное вложение съедало бы полный лимит вместо ничего.
    ///     Дата в Telegram - с точностью до секунды, поэтому внутри той же секунды порядок
    ///     определяет MessageId: иначе в историю попадали бы сообщения, пришедшие уже после целевого.
    /// </remarks>
    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    [SuppressMessage("Usage", "CA2241:Provide correct arguments to formatting methods")]
    private async Task<DbChatMessage[]> SelectContextMessagesCoreAsync(
        long chatId,
        int messageId,
        DateTime cutoffDate,
        CancellationToken cancellationToken)
    {
        var resultAccumulator = new List<DbChatMessage>();
        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            await using (var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken))
            {
                var messageIdParam = new NpgsqlParameter($"{nameof(DbChatMessage.MessageId)}", messageId);
                var chatIdParam = new NpgsqlParameter($"{nameof(DbChatMessage.ChatId)}", chatId);
                var cutoffDateParam = new NpgsqlParameter("cutoff_date", cutoffDate);
                var sql = FormattableStringFactory.Create(
                    $"""
                     SELECT
                         {ChatMessageColumns}
                     FROM (
                              SELECT
                                  {ChatMessageColumns},
                                  SUM(COALESCE(LENGTH("{nameof(DbChatMessage.Text)}"), 0)
                                      + COALESCE(LENGTH("{nameof(DbChatMessage.Caption)}"), 0)
                                      + COALESCE((
                                          SELECT SUM(LEAST(
                                              COALESCE(LENGTH(m."{nameof(DbChatMessageMedia.ShortDescription)}"), 0),
                                              {MediaDescriptionLimits.ShortMaxLength}))
                                          FROM "{nameof(BotDbContext.ChatMessageMedia)}" m
                                          WHERE m."{nameof(DbChatMessageMedia.ChatMessageId)}" = ch."{nameof(DbChatMessage.Id)}"
                                      ), 0)) OVER (
                                      ORDER BY "{nameof(DbChatMessage.Date)}" DESC, "{nameof(DbChatMessage.MessageId)}" DESC
                                      ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW
                                      ) as cumulative_length,
                                  ROW_NUMBER() OVER (ORDER BY "{nameof(DbChatMessage.Date)}" DESC, "{nameof(DbChatMessage.MessageId)}" DESC) as message_number
                              FROM "{nameof(BotDbContext.ChatHistory)}" ch
                              WHERE "{nameof(DbChatMessage.ChatId)}" = @{nameof(DbChatMessage.ChatId)}
                                AND (
                                    "{nameof(DbChatMessage.Date)}" < @cutoff_date
                                    OR (
                                        "{nameof(DbChatMessage.Date)}" = @cutoff_date
                                        AND "{nameof(DbChatMessage.MessageId)}" <> 0
                                        AND "{nameof(DbChatMessage.MessageId)}" < @{nameof(DbChatMessage.MessageId)}
                                    )
                                )
                                AND NOT EXISTS (
                                     SELECT 1
                                     FROM "{nameof(BotDbContext.KickedUsers)}" k
                                     WHERE k."{nameof(DbKickedUser.ChatId)}" = ch."{nameof(DbChatMessage.ChatId)}"
                                       AND k."{nameof(DbKickedUser.UserId)}" = ch."{nameof(DbChatMessage.FromUserId)}"
                                )
                              ORDER BY "{nameof(DbChatMessage.Date)}" DESC, "{nameof(DbChatMessage.MessageId)}" DESC
                              LIMIT {ContextMessagesLimit}
                          ) as subquery
                     WHERE cumulative_length <= {ContextLengthBudget} OR message_number = 1
                     ORDER BY "{nameof(DbChatMessage.Date)}" DESC, "{nameof(DbChatMessage.MessageId)}" DESC;
                     """,
                    chatIdParam,
                    cutoffDateParam,
                    messageIdParam);
                var dbResults = await dbContext.ChatHistory.FromSql(sql).AsNoTracking().ToListAsync(cancellationToken);
                await LoadMediaAsync(dbContext, dbResults, cancellationToken);
                resultAccumulator.AddRange(dbResults.OrderBy(x => x.Date).ThenBy(x => x.MessageId));
                await transaction.CommitAsync(cancellationToken);
            }
        }

        return resultAccumulator.ToArray();
    }

    /// <summary>
    ///     Догружает вложения к сообщениям, выбранным сырым SQL.
    /// </summary>
    /// <remarks>
    ///     Отдельным запросом, а не через Include: сырой запрос истории с оконной функцией
    ///     и бюджетом по длине EF в подзапрос не завернёт.
    /// </remarks>
    private static async Task LoadMediaAsync(
        BotDbContext dbContext,
        List<DbChatMessage> messages,
        CancellationToken cancellationToken)
    {
        if (messages.Count is 0)
        {
            return;
        }

        var messageIds = messages.Select(x => x.Id).ToArray();
        var media = await dbContext.ChatMessageMedia
            .AsNoTracking()
            .Where(x => messageIds.Contains(x.ChatMessageId))
            .OrderBy(x => x.Order)
            .ToListAsync(cancellationToken);
        if (media.Count is 0)
        {
            return;
        }

        var mediaByMessage = media.ToLookup(x => x.ChatMessageId);
        foreach (var message in messages)
        {
            foreach (var item in mediaByMessage[message.Id])
            {
                message.Media.Add(item);
            }
        }
    }

    /// <summary>
    ///     Переносит в уже сохранённую строку то, что могло измениться: правку текста, подписи или
    ///     вложений и свежие данные об авторе.
    /// </summary>
    /// <remarks>
    ///     Вложения пересоздаются, только если поменялся сам набор файлов: иначе повторная
    ///     доставка апдейта или правка одного текста стёрли бы уже готовые описания.
    /// </remarks>
    private static void ApplyUpdate(DbChatMessage existing, DbChatMessage incoming)
    {
        existing.MessageThreadId = incoming.MessageThreadId;
        existing.ReplyToMessageId = incoming.ReplyToMessageId;
        existing.ReplyToQuoteText = incoming.ReplyToQuoteText;
        existing.FromUserId = incoming.FromUserId;
        existing.FromUsername = incoming.FromUsername;
        existing.FromFirstName = incoming.FromFirstName;
        existing.FromLastName = incoming.FromLastName;
        existing.Text = incoming.Text;
        existing.Caption = incoming.Caption;
        existing.MediaGroupId = incoming.MediaGroupId;
        if (incoming.EditDate is not null)
        {
            existing.EditDate = incoming.EditDate;
        }

        var existingFiles = existing.Media
            .OrderBy(static x => x.Order)
            .Select(static x => (x.Kind, x.FileUniqueId))
            .ToArray();
        var incomingFiles = incoming.Media
            .OrderBy(static x => x.Order)
            .Select(static x => (x.Kind, x.FileUniqueId))
            .ToArray();
        if (existingFiles.SequenceEqual(incomingFiles))
        {
            return;
        }

        // Связь обязательная, поэтому убранные из коллекции вложения EF удалит как сирот
        existing.Media.Clear();
        foreach (var media in incoming.Media)
        {
            existing.Media.Add(media);
        }
    }

    private static DbChatMessage CreateDbChatMessage(Message message, User self, AppliedCustomPrompt customPrompt)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(customPrompt);
        var isSelfMessage = self.Id == message.From?.Id;
        var dbChatMessage = new DbChatMessage(
            message.Id,
            message.Chat.Id,
            message.MessageThreadId,
            message.ReplyToMessage?.Id,
            SurrogatePairSanitizer.SanitizeInvalidUtf16(message.Quote?.Text),
            message.Date,
            message.From?.Id,
            SurrogatePairSanitizer.SanitizeInvalidUtf16(message.From?.Username),
            SurrogatePairSanitizer.SanitizeInvalidUtf16(message.From?.FirstName),
            SurrogatePairSanitizer.SanitizeInvalidUtf16(message.From?.LastName),
            SurrogatePairSanitizer.SanitizeInvalidUtf16(message.Text),
            SurrogatePairSanitizer.SanitizeInvalidUtf16(message.Caption),
            isSelfMessage,
            message.MediaGroupId,
            customPrompt.Scope,
            customPrompt.UserId)
        {
            EphemeralMessageId = message.EphemeralMessageId,
            EphemeralReceiverUserId = message.ReceiverUser?.Id,
            EditDate = message.EditDate
        };
        foreach (var media in TelegramMessageMediaExtractor.Extract(message))
        {
            dbChatMessage.Media.Add(media);
        }

        return dbChatMessage;
    }
}

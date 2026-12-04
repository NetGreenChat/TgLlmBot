using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TgLlmBot.DataAccess;
using TgLlmBot.DataAccess.Models;

namespace TgLlmBot.Services.DataAccess.Limits;

[SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
public class DefaultLlmLimitsService : ILlmLimitsService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly TimeProvider _timeProvider;

    public DefaultLlmLimitsService(IServiceScopeFactory serviceScopeFactory, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceScopeFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _serviceScopeFactory = serviceScopeFactory;
        _timeProvider = timeProvider;
    }

    public async Task<LlmUsageReservation?> TryConsumeAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        // Без лимита - просто считаем обращения
        const string unlimitedSql = $"""
                                     INSERT INTO "{nameof(BotDbContext.Usage)}" AS u ("{nameof(DbChatUsage.ChatId)}", "{nameof(DbChatUsage.UserId)}", "{nameof(DbChatUsage.Date)}", "{nameof(DbChatUsage.Used)}")
                                     VALUES (@{nameof(DbChatUsage.ChatId)}, @{nameof(DbChatUsage.UserId)}, @{nameof(DbChatUsage.Date)}, 1)
                                     ON CONFLICT ("{nameof(DbChatUsage.ChatId)}", "{nameof(DbChatUsage.UserId)}", "{nameof(DbChatUsage.Date)}")
                                     DO UPDATE SET "{nameof(DbChatUsage.Used)}" = u."{nameof(DbChatUsage.Used)}" + 1
                                     RETURNING u."{nameof(DbChatUsage.Used)}" AS "Value";
                                     """;
        // С лимитом - счётчик растёт, только пока не упёрся в лимит; иначе строка не вернётся
        const string limitedSql = $"""
                                   INSERT INTO "{nameof(BotDbContext.Usage)}" AS u ("{nameof(DbChatUsage.ChatId)}", "{nameof(DbChatUsage.UserId)}", "{nameof(DbChatUsage.Date)}", "{nameof(DbChatUsage.Used)}")
                                   VALUES (@{nameof(DbChatUsage.ChatId)}, @{nameof(DbChatUsage.UserId)}, @{nameof(DbChatUsage.Date)}, 1)
                                   ON CONFLICT ("{nameof(DbChatUsage.ChatId)}", "{nameof(DbChatUsage.UserId)}", "{nameof(DbChatUsage.Date)}")
                                   DO UPDATE SET "{nameof(DbChatUsage.Used)}" = u."{nameof(DbChatUsage.Used)}" + 1
                                   WHERE u."{nameof(DbChatUsage.Used)}" < @Limit
                                   RETURNING u."{nameof(DbChatUsage.Used)}" AS "Value";
                                   """;
        cancellationToken.ThrowIfCancellationRequested();
        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            var date = _timeProvider.GetUtcNow().UtcDateTime.Date;
            var limit = await GetEffectiveLimitAsync(dbContext, chatId, userId, cancellationToken);
            if (limit is 0)
            {
                return null;
            }

            var parameters = new[]
            {
                new NpgsqlParameter($"{nameof(DbChatUsage.ChatId)}", chatId),
                new NpgsqlParameter($"{nameof(DbChatUsage.UserId)}", userId),
                new NpgsqlParameter($"{nameof(DbChatUsage.Date)}", date),
                new NpgsqlParameter("Limit", limit ?? 0)
            };
            var used = limit is null
                ? await dbContext.Database.SqlQueryRaw<int>(unlimitedSql, parameters[..3]).ToListAsync(cancellationToken)
                : await dbContext.Database.SqlQueryRaw<int>(limitedSql, parameters).ToListAsync(cancellationToken);
            return used.Count is 0 ? null : new LlmUsageReservation(chatId, userId, date);
        }
    }

    public async Task RefundAsync(LlmUsageReservation reservation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        const string sql = $"""
                            UPDATE "{nameof(BotDbContext.Usage)}"
                            SET "{nameof(DbChatUsage.Used)}" = "{nameof(DbChatUsage.Used)}" - 1
                            WHERE "{nameof(DbChatUsage.ChatId)}" = @{nameof(DbChatUsage.ChatId)}
                              AND "{nameof(DbChatUsage.UserId)}" = @{nameof(DbChatUsage.UserId)}
                              AND "{nameof(DbChatUsage.Date)}" = @{nameof(DbChatUsage.Date)}
                              AND "{nameof(DbChatUsage.Used)}" > 0;
                            """;
        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            await dbContext.Database.ExecuteSqlRawAsync(
                sql,
                [
                    new NpgsqlParameter($"{nameof(DbChatUsage.ChatId)}", reservation.ChatId),
                    new NpgsqlParameter($"{nameof(DbChatUsage.UserId)}", reservation.UserId),
                    new NpgsqlParameter($"{nameof(DbChatUsage.Date)}", reservation.Date)
                ],
                cancellationToken);
        }
    }

    public async Task SetDailyLimitsAsync(long chatId, long userId, int limit, CancellationToken cancellationToken)
    {
        const string sql = $"""
                                INSERT INTO "{nameof(BotDbContext.Limits)}" ("{nameof(DbUserLimit.ChatId)}", "{nameof(DbUserLimit.UserId)}", "{nameof(DbUserLimit.Limit)}")
                                VALUES (@{nameof(DbUserLimit.ChatId)}, @{nameof(DbUserLimit.UserId)}, @{nameof(DbUserLimit.Limit)})
                                ON CONFLICT ("{nameof(DbUserLimit.ChatId)}", "{nameof(DbUserLimit.UserId)}") DO UPDATE SET "{nameof(DbUserLimit.Limit)}" = @{nameof(DbUserLimit.Limit)};
                            """;
        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            await dbContext.Database.ExecuteSqlRawAsync(
                sql,
                [
                    new NpgsqlParameter($"{nameof(DbUserLimit.ChatId)}", chatId),
                    new NpgsqlParameter($"{nameof(DbUserLimit.UserId)}", userId),
                    new NpgsqlParameter($"{nameof(DbUserLimit.Limit)}", limit)
                ],
                cancellationToken);
        }
    }

    public async Task SetChatDailyLimitAsync(long chatId, int limit, CancellationToken cancellationToken)
    {
        const string sql = $"""
                                INSERT INTO "{nameof(BotDbContext.ChatLimits)}" ("{nameof(DbChatLimit.ChatId)}", "{nameof(DbChatLimit.Limit)}")
                                VALUES (@{nameof(DbChatLimit.ChatId)}, @{nameof(DbChatLimit.Limit)})
                                ON CONFLICT ("{nameof(DbChatLimit.ChatId)}") DO UPDATE SET "{nameof(DbChatLimit.Limit)}" = @{nameof(DbChatLimit.Limit)};
                            """;
        cancellationToken.ThrowIfCancellationRequested();
        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            await dbContext.Database.ExecuteSqlRawAsync(
                sql,
                [
                    new NpgsqlParameter($"{nameof(DbChatLimit.ChatId)}", chatId),
                    new NpgsqlParameter($"{nameof(DbChatLimit.Limit)}", limit)
                ],
                cancellationToken);
        }
    }

    public async Task RemoveDailyLimitAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            await dbContext.Limits
                .Where(x => x.ChatId == chatId && x.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);
        }
    }

    public async Task RemoveChatDailyLimitAsync(long chatId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using (var asyncScope = _serviceScopeFactory.CreateAsyncScope())
        {
            var dbContext = asyncScope.ServiceProvider.GetRequiredService<BotDbContext>();
            await dbContext.ChatLimits
                .Where(x => x.ChatId == chatId)
                .ExecuteDeleteAsync(cancellationToken);
        }
    }

    /// <summary>
    ///     Действующий лимит участника: персональный перебивает общечатовый.
    /// </summary>
    /// <remarks>
    ///     !set_limit ставят точечно и уже зная, что в чате есть !set_chat_limit, поэтому именно
    ///     он должен решать судьбу конкретного человека.
    /// </remarks>
    private static async Task<int?> GetEffectiveLimitAsync(
        BotDbContext dbContext,
        long chatId,
        long userId,
        CancellationToken cancellationToken)
    {
        var personalLimit = await dbContext.Limits.AsNoTracking()
            .Where(x => x.UserId == userId && x.ChatId == chatId)
            .Select(static x => (int?) x.Limit)
            .FirstOrDefaultAsync(cancellationToken);
        if (personalLimit is not null)
        {
            return personalLimit;
        }

        return await dbContext.ChatLimits.AsNoTracking()
            .Where(x => x.ChatId == chatId)
            .Select(static x => (int?) x.Limit)
            .FirstOrDefaultAsync(cancellationToken);
    }
}

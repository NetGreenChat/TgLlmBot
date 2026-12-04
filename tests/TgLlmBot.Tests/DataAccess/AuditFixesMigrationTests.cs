using Microsoft.EntityFrameworkCore.Migrations.Operations;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Migrations;

namespace TgLlmBot.Tests.DataAccess;

public class AuditFixesMigrationTests
{
    /// <summary>
    ///     Виды вложений, которых до миграции AuditFixes не было.
    /// </summary>
    private static readonly DbMediaKind[] KindsAddedByMigration =
    [
        DbMediaKind.Audio,
        DbMediaKind.Voice,
        DbMediaKind.Document,
        DbMediaKind.Poll,
        DbMediaKind.Location,
        DbMediaKind.Contact,
        DbMediaKind.Other
    ];

    [Fact]
    public void Down_FirstTurnsNewMediaKindsIntoUnknown()
    {
        var migration = new _20261204100736_AuditFixes
        {
            ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL"
        };

        var operations = migration.DownOperations;

        // Самым первым шагом: дальше откат уже ничего не должен трогать в этих строках
        var first = Assert.IsType<SqlOperation>(operations[0]);
        Assert.Contains("UPDATE \"ChatMessageMedia\"", first.Sql, StringComparison.Ordinal);
        Assert.Contains($"SET \"Kind\" = '{nameof(DbMediaKind.Unknown)}'", first.Sql, StringComparison.Ordinal);
        Assert.All(KindsAddedByMigration, kind => Assert.Contains($"'{kind}'", first.Sql, StringComparison.Ordinal));
        // Виды, которые знает и старый код, остаются как есть
        Assert.DoesNotContain($"'{nameof(DbMediaKind.Photo)}'", first.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain($"'{nameof(DbMediaKind.Sticker)}'", first.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain($"'{nameof(DbMediaKind.Animation)}'", first.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain($"'{nameof(DbMediaKind.Video)}'", first.Sql, StringComparison.Ordinal);
    }
}

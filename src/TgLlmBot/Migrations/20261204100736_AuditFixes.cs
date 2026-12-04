using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TgLlmBot.Migrations;

/// <inheritdoc />
public partial class _20261204100736_AuditFixes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Одно сообщение чата - одна строка: дубли от повторной доставки апдейтов убираем,
        // оставляя самую свежую (uuidv7 растёт со временем), иначе уникальный индекс не создастся.
        // Эфемерные сообщения (MessageId = 0) не трогаем - у них уникальности нет
        migrationBuilder.Sql(
            """
            DELETE FROM "ChatHistory" a
            USING "ChatHistory" b
            WHERE a."ChatId" = b."ChatId"
              AND a."MessageId" = b."MessageId"
              AND a."MessageId" <> 0
              AND a."Id" < b."Id";
            """);

        // Кэш описаний становится своим у каждого чата. Старые записи к чату не отнести, и в них
        // могли попасть подробности чужой истории - описания снимутся заново
        migrationBuilder.Sql("""DELETE FROM "MediaDescriptions";""");

        migrationBuilder.DropIndex(
            name: "IX_Usage_Date",
            table: "Usage");

        migrationBuilder.DropPrimaryKey(
            name: "PK_MediaDescriptions",
            table: "MediaDescriptions");

        migrationBuilder.DropIndex(
            name: "idx_chatmessagemedia_fileuniqueid",
            table: "ChatMessageMedia");

        migrationBuilder.DropIndex(
            name: "idx_chatmessagemedia_status",
            table: "ChatMessageMedia");

        migrationBuilder.DropIndex(
            name: "idx_chathistory_chatid_messageid_date",
            table: "ChatHistory");

        migrationBuilder.DropIndex(
            name: "idx_chathistory_messageid_chatid",
            table: "ChatHistory");

        migrationBuilder.AddColumn<long>(
            name: "ChatId",
            table: "MediaDescriptions",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AlterColumn<long>(
            name: "ChatId",
            table: "ChatSystemPrompts",
            type: "bigint",
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint")
            .OldAnnotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

        migrationBuilder.AddColumn<int>(
            name: "Attempts",
            table: "ChatMessageMedia",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "Duration",
            table: "ChatMessageMedia",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FileName",
            table: "ChatMessageMedia",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "FileSize",
            table: "ChatMessageMedia",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MimeType",
            table: "ChatMessageMedia",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AlterColumn<long>(
            name: "ChatId",
            table: "ChatLimits",
            type: "bigint",
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint")
            .OldAnnotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

        migrationBuilder.AddColumn<DateTime>(
            name: "EditDate",
            table: "ChatHistory",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "EphemeralMessageId",
            table: "ChatHistory",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "EphemeralReceiverUserId",
            table: "ChatHistory",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddPrimaryKey(
            name: "PK_MediaDescriptions",
            table: "MediaDescriptions",
            columns: new[] { "ChatId", "FileUniqueId" });

        migrationBuilder.CreateIndex(
            name: "idx_chatmessagemedia_pending",
            table: "ChatMessageMedia",
            column: "ChatMessageId",
            filter: "\"Status\" = 'Pending'");

        migrationBuilder.CreateIndex(
            name: "idx_chathistory_chatid_messagethreadid",
            table: "ChatHistory",
            columns: new[] { "ChatId", "MessageThreadId" },
            filter: "\"MessageThreadId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_chathistory_chatid_messageid",
            table: "ChatHistory",
            columns: new[] { "ChatId", "MessageId" },
            unique: true,
            filter: "\"MessageId\" <> 0");

        // Значения по умолчанию нужны были только для заполнения уже существующих строк: модель их
        // не знает, а EF всегда пишет значения явно
        migrationBuilder.Sql("""ALTER TABLE "MediaDescriptions" ALTER COLUMN "ChatId" DROP DEFAULT;""");
        migrationBuilder.Sql("""ALTER TABLE "MediaDescriptions" ALTER COLUMN "IsFallback" DROP DEFAULT;""");
        migrationBuilder.Sql("""ALTER TABLE "ChatMessageMedia" ALTER COLUMN "Attempts" DROP DEFAULT;""");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Код до этой миграции знает только картинки, стикеры, гифки и видео: вложение любого
        // из видов, появившихся вместе с ней, он не прочитает и упадёт на загрузке истории.
        // Такие вложения становятся вложениями неизвестного вида - их описания остаются на месте
        migrationBuilder.Sql(
            """
            UPDATE "ChatMessageMedia"
            SET "Kind" = 'Unknown'
            WHERE "Kind" IN ('Audio', 'Voice', 'Document', 'Poll', 'Location', 'Contact', 'Other');
            """);

        // Ключ кэша снова станет одним FileUniqueId - у разных чатов он может совпадать
        migrationBuilder.Sql("""DELETE FROM "MediaDescriptions";""");

        migrationBuilder.DropPrimaryKey(
            name: "PK_MediaDescriptions",
            table: "MediaDescriptions");

        migrationBuilder.DropIndex(
            name: "idx_chatmessagemedia_pending",
            table: "ChatMessageMedia");

        migrationBuilder.DropIndex(
            name: "idx_chathistory_chatid_messagethreadid",
            table: "ChatHistory");

        migrationBuilder.DropIndex(
            name: "ux_chathistory_chatid_messageid",
            table: "ChatHistory");

        migrationBuilder.DropColumn(
            name: "ChatId",
            table: "MediaDescriptions");

        migrationBuilder.DropColumn(
            name: "Attempts",
            table: "ChatMessageMedia");

        migrationBuilder.DropColumn(
            name: "Duration",
            table: "ChatMessageMedia");

        migrationBuilder.DropColumn(
            name: "FileName",
            table: "ChatMessageMedia");

        migrationBuilder.DropColumn(
            name: "FileSize",
            table: "ChatMessageMedia");

        migrationBuilder.DropColumn(
            name: "MimeType",
            table: "ChatMessageMedia");

        migrationBuilder.DropColumn(
            name: "EditDate",
            table: "ChatHistory");

        migrationBuilder.DropColumn(
            name: "EphemeralMessageId",
            table: "ChatHistory");

        migrationBuilder.DropColumn(
            name: "EphemeralReceiverUserId",
            table: "ChatHistory");

        migrationBuilder.AlterColumn<long>(
            name: "ChatId",
            table: "ChatSystemPrompts",
            type: "bigint",
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint")
            .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

        migrationBuilder.AlterColumn<long>(
            name: "ChatId",
            table: "ChatLimits",
            type: "bigint",
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint")
            .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

        migrationBuilder.AddPrimaryKey(
            name: "PK_MediaDescriptions",
            table: "MediaDescriptions",
            column: "FileUniqueId");

        migrationBuilder.CreateIndex(
            name: "IX_Usage_Date",
            table: "Usage",
            column: "Date");

        migrationBuilder.CreateIndex(
            name: "idx_chatmessagemedia_fileuniqueid",
            table: "ChatMessageMedia",
            column: "FileUniqueId");

        migrationBuilder.CreateIndex(
            name: "idx_chatmessagemedia_status",
            table: "ChatMessageMedia",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "idx_chathistory_chatid_messageid_date",
            table: "ChatHistory",
            columns: new[] { "ChatId", "MessageId", "Date" },
            descending: new[] { false, false, true });

        migrationBuilder.CreateIndex(
            name: "idx_chathistory_messageid_chatid",
            table: "ChatHistory",
            columns: new[] { "MessageId", "ChatId" });

        migrationBuilder.Sql("""ALTER TABLE "MediaDescriptions" ALTER COLUMN "IsFallback" SET DEFAULT false;""");
    }
}

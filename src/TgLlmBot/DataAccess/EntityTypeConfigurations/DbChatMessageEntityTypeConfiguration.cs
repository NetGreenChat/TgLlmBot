using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TgLlmBot.DataAccess.Models;

namespace TgLlmBot.DataAccess.EntityTypeConfigurations;

public class DbChatMessageEntityTypeConfiguration : IEntityTypeConfiguration<DbChatMessage>
{
    public void Configure(EntityTypeBuilder<DbChatMessage> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasColumnType("uuid")
            .HasDefaultValueSql("uuidv7()");
        builder.Property(x => x.FromUsername).HasMaxLength(32);
        builder.Property(x => x.FromFirstName).HasMaxLength(64);
        builder.Property(x => x.FromLastName).HasMaxLength(64);
        builder.Property(x => x.Text).HasMaxLength(4096);
        builder.Property(x => x.Caption).HasMaxLength(4096);
        // Цитата - кусок чужого текста или подписи, так что больше их лимита быть не может
        builder.Property(x => x.ReplyToQuoteText).HasMaxLength(4096);
        builder.Property(x => x.MediaGroupId).HasMaxLength(64);
        // Перечисление строкой - как и у вложений: в базу чаще смотрят глазами, чем джойнят по ней
        builder.Property(x => x.CustomPromptScope).HasConversion<string>().HasMaxLength(32).IsRequired();

        // Одно сообщение чата - одна строка: правка обновляет её, а не дописывает дубль.
        // Эфемерные сообщения Telegram отдаёт с MessageId = 0, у них уникальности нет
        builder.HasIndex(e => new
            {
                e.ChatId,
                e.MessageId
            })
            .HasDatabaseName("ux_chathistory_chatid_messageid")
            .IsUnique()
            .HasFilter("\"MessageId\" <> 0");

        // Окно истории: последние сообщения чата (ChatId, Date DESC)
        builder.HasIndex(e => new
            {
                e.ChatId,
                e.Date
            })
            .HasDatabaseName("idx_chathistory_chatid_date_desc")
            .IsDescending(false, true); // ChatId ASC, Date DESC

        // Сборка альбома обратно в одно логическое сообщение
        builder.HasIndex(e => new
            {
                e.ChatId,
                e.MediaGroupId
            })
            .HasDatabaseName("idx_chathistory_chatid_mediagroupid")
            .HasFilter("\"MediaGroupId\" IS NOT NULL");

        // Ветка реплаев: сообщения одной цепочки ответов друг на друга
        builder.HasIndex(e => new
            {
                e.ChatId,
                e.MessageThreadId
            })
            .HasDatabaseName("idx_chathistory_chatid_messagethreadid")
            .HasFilter("\"MessageThreadId\" IS NOT NULL");
    }
}

using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgLlmBot.Services.Resources;

namespace TgLlmBot.Commands.Shared.Replies;

/// <summary>
///     Ответ на команду: отправка в чат реплаем на сообщение с командой и сохранение ответа в историю.
/// </summary>
/// <remarks>
///     <para>
///         Ответы команд - такие же реплики бота, как ответы LLM: на вывод <c>!help</c> или <c>!model</c>
///         отвечают «Альфа, а что значит X?», и без сохранения модель не видела бы, о чём речь.
///     </para>
///     <para>
///         Если сообщение с командой успели удалить, ответ уходит без реплая, а не теряется. В теме
///         форума ответ уходит в ту же тему. В обычном чате <see cref="Message.MessageThreadId" /> - это
///         ветка реплаев, а не тема, и в Telegram она не передаётся.
///     </para>
///     <para>
///         Не удалось сохранить ответ в историю - это только запись в лог: ответ уже у пользователя,
///         и ошибка базы не должна превращаться в повторную отправку.
///     </para>
/// </remarks>
public interface ITelegramCommandResponder
{
    /// <summary>
    ///     Отвечает на сообщение текстом.
    /// </summary>
    /// <returns>Отправленное сообщение.</returns>
    Task<Message> ReplyAsync(
        Message request,
        string text,
        ParseMode parseMode,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Отвечает на сообщение встроенной картинкой бота с необязательной подписью.
    /// </summary>
    /// <remarks>
    ///     Что на картинке, бот знает и сам: её описание сразу записывается в историю, и
    ///     vision-модель такую картинку не описывает. Не записалось - только запись в лог: тогда
    ///     картинку опишет фоновое распознавание.
    /// </remarks>
    /// <returns>Отправленное сообщение.</returns>
    Task<Message> ReplyWithPhotoAsync(
        Message request,
        EmbeddedImage photo,
        string? caption,
        ParseMode parseMode,
        CancellationToken cancellationToken);
}

using System.Threading;
using System.Threading.Tasks;
using Telegram.Bot.Types;

namespace TgLlmBot.Commands.Shared.Admins;

/// <summary>
///     Проверка, что команду прислал администратор чата, которому можно менять настройки бота:
///     системный промпт чата и лимиты.
/// </summary>
public interface IChatAdminVerifier
{
    /// <summary>
    ///     Прислал ли сообщение администратор с правом менять настройки бота в этом чате.
    /// </summary>
    /// <remarks>
    ///     <list type="bullet">
    ///         <item>
    ///             <description>личка - да: личный чат есть в списке разрешённых, значит, это владелец бота;</description>
    ///         </item>
    ///         <item>
    ///             <description>
    ///                 анонимный администратор группы (сообщение от имени самой группы) - да: так писать
    ///                 умеют только администраторы;
    ///             </description>
    ///         </item>
    ///         <item>
    ///             <description>
    ///                 участник группы - только создатель чата или администратор с правом менять
    ///                 информацию о чате (<c>can_change_info</c>) или ограничивать участников
    ///                 (<c>can_restrict_members</c>): «титульный» администратор без прав - нет;
    ///             </description>
    ///         </item>
    ///         <item>
    ///             <description>всё остальное (сообщение от имени канала, неизвестный автор, канал) - нет.</description>
    ///         </item>
    ///     </list>
    /// </remarks>
    Task<bool> IsAdminAsync(Message message, CancellationToken cancellationToken);
}

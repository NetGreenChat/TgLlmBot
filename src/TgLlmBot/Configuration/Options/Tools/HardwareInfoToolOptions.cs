using System.ComponentModel.DataAnnotations;

namespace TgLlmBot.Configuration.Options.Tools;

/// <summary>
///     Инструмент, который отвечает готовым описанием железа.
/// </summary>
public class HardwareInfoToolOptions
{
    /// <summary>
    ///     Отдавать инструмент модели. По умолчанию выключено.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    ///     Описание машины: процессор, память, диски, видеокарты, операционная система. Обязательно,
    ///     если инструмент включён.
    /// </summary>
    /// <remarks>
    ///     Модель перескажет его любому, кто спросит, поэтому серийным номерам, адресам и прочему,
    ///     чего участникам чатов знать не нужно, здесь не место.
    /// </remarks>
    [MaxLength(10000)]
    public string? Description { get; set; }
}

namespace TgLlmBot.Services.Telegram.Markdown.Internal.Formatting;

/// <summary>
///     Ссылка на сущность, открытую в <see cref="FormattedTextBuilder" />. Пустая ссылка означает, что сущность
///     не открывалась (например, жирный внутри жирного или что угодно внутри кода) и закрывать нечего.
/// </summary>
/// <param name="Id">Идентификатор открытой сущности, 0 - пустая ссылка.</param>
internal readonly record struct EntityHandle(int Id)
{
    /// <summary>
    ///     Пустая ссылка: сущность не открывалась.
    /// </summary>
    public bool IsNone => Id == 0;
}

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;

namespace TgLlmBot.Services.Resources;

/// <summary>
///     Картинки, которыми отвечает бот, - вместе с описаниями того, что на них изображено.
/// </summary>
public static class EmbeddedResources
{
    /// <summary>
    ///     «Нет» - отказ: команда доступна только администраторам.
    /// </summary>
    public static readonly EmbeddedImage No = new(
        ReadResource("no.jpg"),
        "no.jpg",
        "Мем: Багз Банни крупным планом с надменно-пренебрежительным выражением морды, внизу надпись «no» — категоричный отказ.");

    /// <summary>
    ///     «Горшочек, не вари» - дневной лимит обращений исчерпан.
    /// </summary>
    public static readonly EmbeddedImage Stop = new(
        ReadResource("stop.jpg"),
        "stop.jpg",
        "Мем: бело-полосатый котёнок закопан по шею в рассыпанную крупу, видна только голова. Надпись крупными белыми буквами: «ГОРШОЧЕК НЕ ВАРИ» — отсылка к сказке, означает «хватит, остановись».");

    /// <summary>
    ///     Стикер <c>!sticker alz</c>.
    /// </summary>
    public static readonly EmbeddedImage Alz = new(
        ReadResource("alz.jpg"),
        "alz.jpg",
        "Мем: аниме-девушка со светлыми волосами и розовыми глазами хитро улыбается, прикрыв губы пальцами. Надпись сверху: «ПОСТИТЬ ОДНИ И ТЕ ЖЕ КАРТИНКИ В ПАБЛИК ДЛЯ ЛЮДЕЙ С АЛЬЦГЕЙМЕРОМ», снизу: «ОХУЕННО».");

    /// <summary>
    ///     Стикер <c>!sticker hands</c>.
    /// </summary>
    public static readonly EmbeddedImage Hands = new(
        ReadResource("hands.jpg"),
        "hands.jpg",
        "Скриншот переписки в Telegram: два сообщения одного собеседника с аватаркой-фото мужчины — «Код пишут только умственно отсталые нынче.» и «Которые больше ничего не умеют» (оба в 12:55 AM).");

    [SuppressMessage("Style", "IDE0063:Use simple \'using\' statement")]
    [SuppressMessage("ReSharper", "ConvertToUsingDeclaration")]
    private static byte[] ReadResource(string name)
    {
        var resourceName = $"TgLlmBot.Resources.{name}";

        using (var resourceStream = typeof(EmbeddedResources).Assembly.GetManifestResourceStream(resourceName))
        {
            if (resourceStream is null)
            {
                throw new InvalidOperationException($"Can't read resource: {resourceName}");
            }

            using (var memoryStream = new MemoryStream())
            {
                resourceStream.CopyTo(memoryStream);
                memoryStream.Seek(0L, SeekOrigin.Begin);
                return memoryStream.ToArray();
            }
        }
    }
}

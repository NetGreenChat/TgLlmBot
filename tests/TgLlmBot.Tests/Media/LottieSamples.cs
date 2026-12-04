using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace TgLlmBot.Tests.Media;

/// <summary>
///     Генераторы Lottie-анимаций для тестов: нормальные стикеры и вредные конструкции из аудита
///     (вложенные группы, вложенные повторители, бомба из прекомпозиций).
/// </summary>
internal static class LottieSamples
{
    private const string ShapeTransform = """{"ty":"tr","p":{"a":0,"k":[0,0]},"a":{"a":0,"k":[0,0]},"s":{"a":0,"k":[100,100]},"r":{"a":0,"k":0},"o":{"a":0,"k":100}}""";

    private const string Ellipse = """{"ty":"el","p":{"a":0,"k":[256,256]},"s":{"a":0,"k":[100,100]}}""";

    private const string Fill = """{"ty":"fl","c":{"a":0,"k":[1,0,0,1]},"o":{"a":0,"k":100}}""";

    private const string LayerTransform = """{"o":{"a":0,"k":100},"r":{"a":0,"k":0},"p":{"a":0,"k":[0,0,0]},"a":{"a":0,"k":[0,0,0]},"s":{"a":0,"k":[100,100,100]}}""";

    private const string MovingCircle = """
                                        {"ty":"gr","nm":"c","it":[
                                          {"ty":"el","nm":"e","p":{"a":1,"k":[{"t":0,"s":[100,256],"e":[412,256],"i":{"x":[0.5],"y":[0.5]},"o":{"x":[0.5],"y":[0.5]}},{"t":179,"s":[412,256]}]},"s":{"a":0,"k":[150,150]}},
                                          {"ty":"fl","nm":"f","c":{"a":1,"k":[{"t":0,"s":[1,0,0,1],"e":[0,0,1,1],"i":{"x":[0.5],"y":[0.5]},"o":{"x":[0.5],"y":[0.5]}},{"t":179,"s":[0,0,1,1]}]},"o":{"a":0,"k":100}},
                                          {"ty":"tr","p":{"a":0,"k":[0,0]},"a":{"a":0,"k":[0,0]},"s":{"a":0,"k":[100,100]},"r":{"a":0,"k":0},"o":{"a":0,"k":100}}]}
                                        """;

    private const string GreenBar = """
                                    {"ty":"gr","nm":"s","it":[
                                      {"ty":"rc","nm":"r","p":{"a":0,"k":[256,420]},"s":{"a":0,"k":[300,40]},"r":{"a":0,"k":0}},
                                      {"ty":"fl","nm":"f","c":{"a":0,"k":[0,0.6,0,1]},"o":{"a":0,"k":100}},
                                      {"ty":"tr","p":{"a":0,"k":[0,0]},"a":{"a":0,"k":[0,0]},"s":{"a":0,"k":[100,100]},"r":{"a":0,"k":0},"o":{"a":0,"k":100}}]}
                                    """;

    /// <summary>
    ///     Трёхсекундный стикер 60 fps: круг едет слева направо и меняет цвет с красного на синий,
    ///     под ним зелёная полоса (как <c>scripts/make_tgs.py</c> из материалов аудита).
    /// </summary>
    public static string Sticker()
    {
        return Wrap([ShapeLayer(1, $"[{MovingCircle}]"), ShapeLayer(2, $"[{GreenBar}]")]);
    }

    /// <summary>
    ///     Устроен как настоящие стикеры Telegram: группы, вложенные на несколько уровней, маска
    ///     и прекомпозиция, на которую ссылаются два слоя.
    /// </summary>
    public static string RealisticSticker(int nestedGroups)
    {
        var mask = """
                   "masksProperties":[{"inv":false,"mode":"a","pt":{"a":0,"k":{"i":[[0,0],[0,0],[0,0]],"o":[[0,0],[0,0],[0,0]],"v":[[0,0],[512,0],[256,512]],"c":true}},"o":{"a":0,"k":100}}]
                   """;
        var deep = NestedGroupsShapes(nestedGroups);
        var asset = $$"""{"id":"comp_0","w":512,"h":512,"layers":[{{ShapeLayer(1, deep)}},{{ShapeLayer(2, $"[{GreenBar}]")}}]}""";
        var maskedLayer = ShapeLayer(3, $"[{MovingCircle}]").Replace("\"ao\":0", "\"ao\":0," + mask, StringComparison.Ordinal);
        return Wrap(
            [PrecompositionLayer(1, "comp_0"), PrecompositionLayer(2, "comp_0"), maskedLayer],
            $"[{asset}]");
    }

    /// <summary>
    ///     Группа в группе в группе... - на 30 000 таких Skottie на Linux переполняет нативный стек.
    /// </summary>
    public static string NestedGroups(int depth)
    {
        return Wrap([ShapeLayer(1, NestedGroupsShapes(depth))]);
    }

    /// <summary>
    ///     Повторители, вложенные друг в друга: копии перемножаются.
    /// </summary>
    public static string NestedRepeaters(int copies, int levels)
    {
        var shape = $$"""{"ty":"gr","it":[{{Ellipse}},{{Fill}},{{ShapeTransform}}]}""";
        for (var i = 0; i < levels; i++)
        {
            var repeater = string.Concat(
                """{"ty":"rp","c":{"a":0,"k":""",
                copies.ToString(CultureInfo.InvariantCulture),
                """},"o":{"a":0,"k":0},"m":1,"tr":{"ty":"tr","p":{"a":0,"k":[0.01,0]},"a":{"a":0,"k":[0,0]},"s":{"a":0,"k":[100,100]},"r":{"a":0,"k":0},"so":{"a":0,"k":100},"eo":{"a":0,"k":100}}}""");
            shape = $$"""{"ty":"gr","it":[{{shape}},{{repeater}},{{ShapeTransform}}]}""";
        }

        return Wrap([ShapeLayer(1, $"[{shape}]")]);
    }

    /// <summary>
    ///     Каждая прекомпозиция - <paramref name="fanout" /> ссылок на следующую: Skottie строит
    ///     копию на каждую ссылку, и 24 уровня по 2 ссылки (полкилобайта в gzip) - это 16 миллионов
    ///     копий круга и десятки секунд на кадр.
    /// </summary>
    public static string PrecompositionBomb(int levels, int fanout)
    {
        var assets = new List<string>(levels);
        for (var i = 0; i < levels; i++)
        {
            var layers = i == levels - 1
                ? [ShapeLayer(1, $$"""[{"ty":"gr","it":[{{Ellipse}},{{Fill}},{{ShapeTransform}}]}]""")]
                : Enumerable.Range(1, fanout).Select(index => PrecompositionLayer(index, $"c{i + 1}")).ToArray();
            assets.Add($$"""{"id":"c{{i}}","w":512,"h":512,"layers":[{{string.Join(',', layers)}}]}""");
        }

        return Wrap([PrecompositionLayer(1, "c0")], $"[{string.Join(',', assets)}]");
    }

    public static string PrecompositionCycle()
    {
        return Wrap(
            [PrecompositionLayer(1, "a")],
            $$"""[{"id":"a","layers":[{{PrecompositionLayer(1, "b")}}]},{"id":"b","layers":[{{PrecompositionLayer(1, "a")}}]}]""");
    }

    public static string ManyLayers(int count)
    {
        return Wrap(Enumerable.Range(1, count).Select(index => ShapeLayer(index, $"[{GreenBar}]")).ToArray());
    }

    public static string ManyShapes(int count)
    {
        var shapes = string.Join(',', Enumerable.Repeat(Ellipse, count));
        return Wrap([ShapeLayer(1, $"[{shapes}]")]);
    }

    public static byte[] Gzip(string json)
    {
        using var target = new MemoryStream();
        using (var gzip = new GZipStream(target, CompressionLevel.SmallestSize, true))
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            gzip.Write(bytes, 0, bytes.Length);
        }

        return target.ToArray();
    }

    private static string NestedGroupsShapes(int depth)
    {
        var builder = new StringBuilder("[");
        for (var i = 0; i < depth; i++)
        {
            builder.Append("""{"ty":"gr","it":[""");
        }

        builder.Append($$"""{"ty":"gr","it":[{{Ellipse}},{{Fill}},{{ShapeTransform}}]}""");
        for (var i = 0; i < depth; i++)
        {
            builder.Append(',').Append(ShapeTransform).Append("]}");
        }

        return builder.Append(']').ToString();
    }

    private static string ShapeLayer(int index, string shapes)
    {
        return $$"""{"ddd":0,"ind":{{index}},"ty":4,"nm":"l","sr":1,"ks":{{LayerTransform}},"ao":0,"shapes":{{shapes}},"ip":0,"op":180,"st":0,"bm":0}""";
    }

    private static string PrecompositionLayer(int index, string referenceId)
    {
        return $$"""{"ddd":0,"ind":{{index}},"ty":0,"nm":"p","refId":"{{referenceId}}","ks":{{LayerTransform}},"ao":0,"w":512,"h":512,"ip":0,"op":180,"st":0,"bm":0}""";
    }

    private static string Wrap(string[] layers, string assets = "[]")
    {
        return $$"""{"tgs":1,"v":"5.5.2","fr":60,"ip":0,"op":180,"w":512,"h":512,"nm":"x","ddd":0,"assets":{{assets}},"layers":[{{string.Join(',', layers)}}]}""";
    }
}

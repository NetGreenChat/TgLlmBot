using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace TgLlmBot.Tests.Media;

/// <summary>
///     Генераторы Lottie-анимаций для тестов: нормальные стикеры и вредные конструкции из аудита
///     (вложенные группы, вложенные повторители, бомба из прекомпозиций) и из его ревью (эффекты и
///     стили слоёв, склейка и смещение путей, тысячи заливок одного пути, пунктир, растушёвка масок).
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

    /// <summary>
    ///     Стикер, у слоя которого есть эффект. «ADBE Layer Control» с типом 5 - ровно то, что
    ///     встречается в настоящих анимациях Telegram, вместе с его вложенным значением (тип 10).
    /// </summary>
    public static string WithLayerEffect(int type, string? matchName)
    {
        var name = matchName is null ? string.Empty : $"\"mn\":\"{matchName}\",";
        var effect = $$$"""{"ty":{{{type.ToString(CultureInfo.InvariantCulture)}}},"nm":"e",{{{name}}}"ix":1,"en":1,"ef":[{"ty":10,"nm":"Layer","mn":"ADBE Layer Control-0001","ix":1,"v":{"a":0,"k":1}}]}""";
        return Wrap([ShapeLayer(1, $"[{MovingCircle}]").Replace("\"ao\":0", "\"ao\":0,\"ef\":[" + effect + "]", StringComparison.Ordinal)]);
    }

    /// <summary>
    ///     Стикер со стилем слоя - тенью.
    /// </summary>
    public static string WithLayerStyle()
    {
        const string shadow = """{"ty":1,"nm":"s","c":{"a":0,"k":[0,0,0,1]},"o":{"a":0,"k":75},"a":{"a":0,"k":135},"s":{"a":0,"k":20},"d":{"a":0,"k":10}}""";
        return Wrap([ShapeLayer(1, $"[{MovingCircle}]").Replace("\"ao\":0", "\"ao\":0,\"sy\":[" + shadow + "]", StringComparison.Ordinal)]);
    }

    /// <summary>
    ///     Звезда: у неё свойство <c>sy</c> - тип (звезда или многоугольник), а не стиль слоя.
    /// </summary>
    public static string Star(string points)
    {
        var star = $$$"""{"ty":"sr","sy":1,"d":1,"pt":{{{points}}},"p":{"a":0,"k":[0,0]},"r":{"a":0,"k":0},"ir":{"a":0,"k":50},"is":{"a":0,"k":0},"or":{"a":0,"k":100},"os":{"a":0,"k":0}}""";
        return Wrap([ShapeLayer(1, $$"""[{"ty":"gr","it":[{{star}},{{Fill}},{{ShapeTransform}}]}]""")]);
    }

    /// <summary>
    ///     Смещение контура пути.
    /// </summary>
    public static string OffsetPath()
    {
        const string offset = """{"ty":"op","a":{"a":0,"k":10},"lj":1,"ml":{"a":0,"k":4}}""";
        return Wrap([ShapeLayer(1, $$"""[{"ty":"gr","it":[{{Polygon(8)}},{{offset}},{{Fill}},{{ShapeTransform}}]}]""")]);
    }

    /// <summary>
    ///     Группы, в каждой два пути по <paramref name="verticesPerPath" /> вершин, склейка в режиме
    ///     <paramref name="mode" /> и заливка; при желании - ещё путь после склейки, который она не трогает.
    /// </summary>
    public static string MergedPaths(int verticesPerPath, int mode, int groups = 1, int verticesAfterMerge = 0)
    {
        var after = verticesAfterMerge > 0 ? Polygon(verticesAfterMerge) + "," : string.Empty;
        var merge = $$"""{"ty":"mm","mm":{{mode.ToString(CultureInfo.InvariantCulture)}}}""";
        var group = $$"""{"ty":"gr","it":[{{Polygon(verticesPerPath)}},{{Polygon(verticesPerPath)}},{{merge}},{{after}}{{Fill}},{{ShapeTransform}}]}""";
        return Wrap([ShapeLayer(1, $"[{string.Join(',', Enumerable.Repeat(group, groups))}]")]);
    }

    /// <summary>
    ///     Путь на <paramref name="vertices" /> вершин и <paramref name="fills" /> заливок под ним:
    ///     каждая заливка рисует путь заново.
    /// </summary>
    public static string PaintedPath(int vertices, int fills, bool animated = false)
    {
        var path = animated ? AnimatedPolygon(vertices) : Polygon(vertices);
        var paints = fills > 0 ? string.Join(',', Enumerable.Repeat(Fill, fills)) + "," : string.Empty;
        return Wrap([ShapeLayer(1, $$"""[{"ty":"gr","it":[{{path}},{{paints}}{{ShapeTransform}}]}]""")]);
    }

    /// <summary>
    ///     Путь во вложенной группе, а заливки - во внешней, после неё: геометрию вложенной группы
    ///     рисует и её собственная заливка, и каждая заливка внешней.
    /// </summary>
    public static string NestedPaintedPath(int vertices, int outerFills)
    {
        var inner = $$"""{"ty":"gr","it":[{{Polygon(vertices)}},{{Fill}},{{ShapeTransform}}]}""";
        var paints = string.Join(',', Enumerable.Repeat(Fill, outerFills));
        return Wrap([ShapeLayer(1, $$"""[{"ty":"gr","it":[{{inner}},{{paints}},{{ShapeTransform}}]}]""")]);
    }

    /// <summary>
    ///     Прекомпозиция с путём на <paramref name="vertices" /> вершин и заливкой, на которую
    ///     ссылаются <paramref name="references" /> слоёв.
    /// </summary>
    public static string ReferencedPath(int vertices, int references)
    {
        var shapes = $$"""[{"ty":"gr","it":[{{Polygon(vertices)}},{{Fill}},{{ShapeTransform}}]}]""";
        var asset = $$"""{"id":"p","w":512,"h":512,"layers":[{{ShapeLayer(1, shapes)}}]}""";
        var layers = Enumerable.Range(1, references).Select(index => PrecompositionLayer(index, "p")).ToArray();
        return Wrap(layers, $"[{asset}]");
    }

    /// <summary>
    ///     Эллипсы, обведённые пунктиром (или с пустым пунктиром - такой Skottie не рисует).
    /// </summary>
    public static string DashedStrokes(int count, bool emptyDashes = false)
    {
        var dashes = emptyDashes
            ? "[]"
            : """[{"n":"d","nm":"dash","v":{"a":0,"k":2}},{"n":"g","nm":"gap","v":{"a":0,"k":10}},{"n":"o","nm":"offset","v":{"a":0,"k":0}}]""";
        var stroke = $$"""{"ty":"st","c":{"a":0,"k":[0,0,0,1]},"o":{"a":0,"k":100},"w":{"a":0,"k":2},"lc":2,"lj":2,"d":{{dashes}}}""";
        var group = $$"""{"ty":"gr","it":[{{Ellipse}},{{stroke}},{{ShapeTransform}}]}""";
        return Wrap([ShapeLayer(1, $"[{string.Join(',', Enumerable.Repeat(group, count))}]")]);
    }

    /// <summary>
    ///     Слой с маской, у которой задана растушёвка (<paramref name="feather" /> - значение
    ///     свойства <c>f</c> как есть, <see langword="null" /> - без растушёвки).
    /// </summary>
    public static string MaskWithFeather(string? feather)
    {
        var featherProperty = feather is null ? string.Empty : ",\"f\":" + feather;
        var mask = $$$"""
                      "hasMask":true,"masksProperties":[{"inv":false,"mode":"a","pt":{"a":0,"k":{"i":[[0,0],[0,0],[0,0]],"o":[[0,0],[0,0],[0,0]],"v":[[0,0],[512,0],[256,512]],"c":true}},"o":{"a":0,"k":100}{{{featherProperty}}}}]
                      """;
        return Wrap([ShapeLayer(1, $"[{MovingCircle}]").Replace("\"ao\":0", "\"ao\":0," + mask, StringComparison.Ordinal)]);
    }

    /// <summary>
    ///     Неподвижный белый круг в центре - как белые значки, которые на белом фоне пропадали.
    /// </summary>
    public static string WhiteCircle()
    {
        const string circle = """{"ty":"el","p":{"a":0,"k":[256,256]},"s":{"a":0,"k":[200,200]}}""";
        const string whiteFill = """{"ty":"fl","c":{"a":0,"k":[1,1,1,1]},"o":{"a":0,"k":100}}""";
        return Wrap([ShapeLayer(1, $$"""[{"ty":"gr","it":[{{circle}},{{whiteFill}},{{ShapeTransform}}]}]""")]);
    }

    /// <summary>
    ///     Анимация, которая ничего не рисует: у круга полностью прозрачная заливка.
    /// </summary>
    public static string Invisible()
    {
        const string transparentFill = """{"ty":"fl","c":{"a":0,"k":[1,0,0,1]},"o":{"a":0,"k":0}}""";
        return Wrap([ShapeLayer(1, $$"""[{"ty":"gr","it":[{{Ellipse}},{{transparentFill}},{{ShapeTransform}}]}]""")]);
    }

    /// <summary>
    ///     Огромные кольца, обведённые мелким пунктиром и уменьшенные до размеров холста: проверку
    ///     такая анимация проходит, но каждое кольцо - около 900 тысяч штрихов (сотня миллисекунд и
    ///     десятки мегабайт на кадр). Нужна, чтобы проверить бюджет времени и памяти отрисовки.
    /// </summary>
    public static string DashedRings(int count)
    {
        const string ring = """{"ty":"el","p":{"a":0,"k":[0,0]},"s":{"a":0,"k":[200000,200000]}}""";
        const string dashedStroke = """{"ty":"st","c":{"a":0,"k":[0,0,0,1]},"o":{"a":0,"k":100},"w":{"a":0,"k":1},"lc":2,"lj":2,"d":[{"n":"d","nm":"dash","v":{"a":0,"k":0.35}},{"n":"g","nm":"gap","v":{"a":0,"k":0.35}},{"n":"o","nm":"offset","v":{"a":1,"k":[{"t":0,"s":[0],"i":{"x":[0.5],"y":[0.5]},"o":{"x":[0.5],"y":[0.5]}},{"t":179,"s":[100]}]}}]}""";
        const string shrink = """{"ty":"tr","p":{"a":0,"k":[256,256]},"a":{"a":0,"k":[0,0]},"s":{"a":0,"k":[0.2,0.2]},"r":{"a":0,"k":0},"o":{"a":0,"k":100}}""";
        var rings = string.Join(',', Enumerable.Repeat($$"""{"ty":"gr","it":[{{ring}},{{dashedStroke}},{{ShapeTransform}}]}""", count));
        return Wrap([ShapeLayer(1, $$"""[{"ty":"gr","it":[{{rings}},{{shrink}}]}]""")]);
    }

    /// <summary>
    ///     Замкнутый путь на <paramref name="vertices" /> вершин: правильный многоугольник.
    /// </summary>
    private static string Polygon(int vertices)
    {
        return $$$"""{"ty":"sh","ks":{"a":0,"k":{{{PathValue(vertices, 0)}}}}}""";
    }

    /// <summary>
    ///     Путь на <paramref name="vertices" /> вершин, который меняется между двумя ключевыми кадрами.
    /// </summary>
    private static string AnimatedPolygon(int vertices)
    {
        return $$$"""{"ty":"sh","ks":{"a":1,"k":[{"t":0,"s":[{{{PathValue(vertices, 0)}}}],"e":[{{{PathValue(vertices, 50)}}}],"i":{"x":0.5,"y":0.5},"o":{"x":0.5,"y":0.5}},{"t":179,"s":[{{{PathValue(vertices, 50)}}}]}]}}""";
    }

    private static string PathValue(int vertices, int shift)
    {
        var points = new StringBuilder();
        var tangents = new StringBuilder();
        for (var i = 0; i < vertices; i++)
        {
            if (i > 0)
            {
                points.Append(',');
                tangents.Append(',');
            }

            var angle = 2 * Math.PI * i / vertices;
            points.Append(CultureInfo.InvariantCulture, $"[{256 + shift + (200 * Math.Cos(angle)):0.##},{256 + (200 * Math.Sin(angle)):0.##}]");
            tangents.Append("[0,0]");
        }

        return $$"""{"i":[{{tangents}}],"o":[{{tangents}}],"v":[{{points}}],"c":true}""";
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

using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class LottieAnimationValidatorTests
{
    [Fact]
    public void Validate_AcceptsOrdinarySticker()
    {
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.Sticker()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(12)]
    public void Validate_AcceptsStickerShapedLikeRealOnes(int nestedGroups)
    {
        // У настоящих анимаций Telegram групп вложено не больше шести, а прекомпозиции и маски - обычное дело
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.RealisticSticker(nestedGroups)));
    }

    [Fact]
    public void Validate_AcceptsDeepestNestingWithinLimit()
    {
        // 27 вложенных групп - это 63 уровня JSON вместе с корнем, слоем и массивами
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.NestedGroups(27)));
    }

    [Theory]
    [InlineData(28)]
    [InlineData(1000)]
    [InlineData(30_000)]
    public void Validate_RejectsDeeplyNestedGroups(int depth)
    {
        Assert.Equal(LottieValidationError.TooDeep, Validate(LottieSamples.NestedGroups(depth)));
    }

    [Theory]
    [InlineData(1000, 1)]
    [InlineData(100, 2)]
    [InlineData(300, 3)]
    public void Validate_RejectsRepeaters(int copies, int levels)
    {
        Assert.Equal(LottieValidationError.Repeater, Validate(LottieSamples.NestedRepeaters(copies, levels)));
    }

    [Fact]
    public void Validate_RejectsRepeaterWrittenWithEscapes()
    {
        var json = LottieSamples.NestedRepeaters(10, 1).Replace("\"ty\":\"rp\"", "\"t\\u0079\":\"r\\u0070\"", StringComparison.Ordinal);

        Assert.Equal(LottieValidationError.Repeater, Validate(json));
    }

    [Fact]
    public void Validate_AcceptsModestPrecompositionFanOut()
    {
        // 2^7 = 128 копий круга - в пределах того, что встречается у настоящих стикеров
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.PrecompositionBomb(8, 2)));
    }

    [Theory]
    [InlineData(16, 2)]
    [InlineData(24, 2)]
    [InlineData(6, 10)]
    public void Validate_RejectsPrecompositionBomb(int levels, int fanout)
    {
        Assert.Equal(LottieValidationError.TooManyInstances, Validate(LottieSamples.PrecompositionBomb(levels, fanout)));
    }

    [Fact]
    public void Validate_RejectsPrecompositionCycle()
    {
        Assert.Equal(LottieValidationError.PrecompositionCycle, Validate(LottieSamples.PrecompositionCycle()));
    }

    [Fact]
    public void Validate_RejectsTooManyLayers()
    {
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.ManyLayers(LottieAnimationValidator.MaxLayers)));
        Assert.Equal(LottieValidationError.TooManyLayers, Validate(LottieSamples.ManyLayers(LottieAnimationValidator.MaxLayers + 1)));
    }

    [Fact]
    public void Validate_RejectsTooManyShapes()
    {
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.ManyShapes(LottieAnimationValidator.MaxShapes)));
        Assert.Equal(LottieValidationError.TooManyShapes, Validate(LottieSamples.ManyShapes(LottieAnimationValidator.MaxShapes + 1)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("""{"layers":[]""")]
    [InlineData("""{"layers":[]} {"layers":[]}""")]
    [InlineData("""{"layers":[] /* comment */}""")]
    public void Validate_RejectsMalformedJson(string json)
    {
        Assert.Equal(LottieValidationError.MalformedJson, Validate(json));
    }

    [Fact]
    public void Validate_RejectsInvalidUtf8InReference()
    {
        var json = Encoding.UTF8.GetBytes(LottieSamples.PrecompositionBomb(2, 1));
        var marker = Encoding.UTF8.GetBytes("\"refId\":\"c");
        var position = json.AsSpan().IndexOf(marker) + marker.Length;
        json[position] = 0xFF;

        Assert.Equal(LottieValidationError.MalformedJson, LottieAnimationValidator.Validate(json));
    }

    [Fact]
    public void Validate_ToleratesByteOrderMark()
    {
        byte[] json = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(LottieSamples.Sticker())];

        Assert.Equal(LottieValidationError.None, LottieAnimationValidator.Validate(json));
    }

    [Theory]
    // Эффекты слоя: размытия (тип 29) и SkSL-шейдер, исполняющий на каждом пикселе код из анимации
    [InlineData("effects_1x30.tgs", LottieValidationError.LayerEffect)]
    [InlineData("effects_1x60.tgs", LottieValidationError.LayerEffect)]
    [InlineData("effects_1x100.tgs", LottieValidationError.LayerEffect)]
    [InlineData("sksl_light.tgs", LottieValidationError.LayerEffect)]
    [InlineData("sksl_heavy.tgs", LottieValidationError.LayerEffect)]
    [InlineData("sksl_heavier.tgs", LottieValidationError.LayerEffect)]
    // Стили слоя: тени и свечения
    [InlineData("styles_glow_30.tgs", LottieValidationError.LayerStyle)]
    [InlineData("styles_glow_100.tgs", LottieValidationError.LayerStyle)]
    [InlineData("styles_shadow_30.tgs", LottieValidationError.LayerStyle)]
    [InlineData("styles_shadow_100.tgs", LottieValidationError.LayerStyle)]
    // Булевы операции над путями: склейка в режиме исключения и смещение контура
    [InlineData("merge_2x300.tgs", LottieValidationError.MergePathsTooComplex)]
    [InlineData("merge_2x1000.tgs", LottieValidationError.MergePathsTooComplex)]
    [InlineData("offset_300.tgs", LottieValidationError.OffsetPath)]
    [InlineData("offset_1000.tgs", LottieValidationError.OffsetPath)]
    // Путь на 500 вершин под тысячей заливок, звезда на 100 000 лучей, 300 растушёванных масок
    [InlineData("paints_500v_1000f.tgs", LottieValidationError.TooManyPaintedVertices)]
    [InlineData("star_100000.tgs", LottieValidationError.TooManyVertices)]
    [InlineData("mask_feather_300x2000.tgs", LottieValidationError.MaskFeather)]
    public void Validate_RejectsCostlyAnimationsFromReview(string fileName, LottieValidationError expected)
    {
        // Все эти файлы - от 0,3 до 14 КБ, проходили прежнюю проверку и съедали при отрисовке
        // гигабайты памяти или секунды и минуты процессора на кадр
        var json = Gunzip(File.ReadAllBytes(Path.Combine(FindSamplesDirectory(), fileName)));

        Assert.Equal(expected, LottieAnimationValidator.Validate(json));
    }

    [Fact]
    public void Validate_AcceptsLayerControlEffect()
    {
        // Единственный эффект, который встречается в настоящих анимациях Telegram
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.WithLayerEffect(5, "ADBE Layer Control")));
    }

    [Theory]
    [InlineData(29, "ADBE Gaussian Blur 2")]
    [InlineData(5, "SkSL Shader")]
    [InlineData(5, "SkSL Color Filter")]
    // Имя безобидное, но по типу Skottie опознает размытие
    [InlineData(29, "ADBE Layer Control")]
    [InlineData(25, "ADBE Layer Control")]
    // Без имени Skottie ищет эффект по типу
    [InlineData(5, null)]
    [InlineData(21, null)]
    public void Validate_RejectsOtherLayerEffects(int type, string? matchName)
    {
        Assert.Equal(LottieValidationError.LayerEffect, Validate(LottieSamples.WithLayerEffect(type, matchName)));
    }

    [Fact]
    public void Validate_RejectsLayerStyle()
    {
        Assert.Equal(LottieValidationError.LayerStyle, Validate(LottieSamples.WithLayerStyle()));
    }

    [Fact]
    public void Validate_AcceptsStarTypeThatSharesNameWithLayerStyles()
    {
        // У звезды "sy" - тип фигуры, а не стиль слоя
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.Star("""{"a":0,"k":5}""")));
    }

    [Fact]
    public void Validate_RejectsOffsetPath()
    {
        Assert.Equal(LottieValidationError.OffsetPath, Validate(LottieSamples.OffsetPath()));
    }

    [Theory]
    [InlineData(250, 2, LottieValidationError.None)]
    [InlineData(251, 2, LottieValidationError.MergePathsTooComplex)]
    [InlineData(251, 5, LottieValidationError.MergePathsTooComplex)]
    // Режим 1 - простое объединение контуров без булевых операций: его вершины не ограничиваются
    [InlineData(1000, 1, LottieValidationError.None)]
    public void Validate_LimitsVerticesOfOneMerge(int verticesPerPath, int mode, LottieValidationError expected)
    {
        // В группе два пути: склейка обрабатывает их вершины вместе
        Assert.Equal(expected, Validate(LottieSamples.MergedPaths(verticesPerPath, mode)));
    }

    [Fact]
    public void Validate_CountsOnlyGeometryAboveTheMerge()
    {
        // Путь после склейки она не трогает: в склейке 2 * 250 вершин, а не 2 * 250 + 1000
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.MergedPaths(250, 2, verticesAfterMerge: 1000)));
    }

    [Fact]
    public void Validate_LimitsVerticesOfAllMerges()
    {
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.MergedPaths(250, 4, groups: 2)));
        Assert.Equal(LottieValidationError.MergePathsTooComplex, Validate(LottieSamples.MergedPaths(250, 4, groups: 3)));
    }

    [Fact]
    public void Validate_LimitsPathVertices()
    {
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.PaintedPath(LottieAnimationValidator.MaxExpandedPathVertices, 1)));
        Assert.Equal(LottieValidationError.TooManyVertices, Validate(LottieSamples.PaintedPath(LottieAnimationValidator.MaxExpandedPathVertices + 1, 0)));
    }

    [Fact]
    public void Validate_CountsAnimatedPathByItsLargestKeyframe()
    {
        // На кадр Skottie рисует один интерполированный путь, а не все ключевые кадры сразу
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.PaintedPath(30_000, 1, animated: true)));
    }

    [Fact]
    public void Validate_LimitsVerticesPaintedByManyFills()
    {
        // Каждая заливка заново рисует весь путь своей группы
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.PaintedPath(500, 100)));
        Assert.Equal(LottieValidationError.TooManyPaintedVertices, Validate(LottieSamples.PaintedPath(500, 101)));
    }

    [Fact]
    public void Validate_CountsGeometryOfNestedGroupForOuterFills()
    {
        // Путь вложенной группы рисуют её заливка и каждая из 99 заливок внешней группы
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.NestedPaintedPath(500, 99)));
        Assert.Equal(LottieValidationError.TooManyPaintedVertices, Validate(LottieSamples.NestedPaintedPath(500, 100)));
    }

    [Fact]
    public void Validate_CountsVerticesOfEveryPrecompositionInstance()
    {
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.ReferencedPath(20_000, 2)));
        Assert.Equal(LottieValidationError.TooManyVertices, Validate(LottieSamples.ReferencedPath(20_000, 3)));
    }

    [Theory]
    [InlineData("""{"a":0,"k":5}""", LottieValidationError.None)]
    [InlineData("""{"a":0,"k":25000}""", LottieValidationError.None)]
    [InlineData("""{"a":0,"k":25001}""", LottieValidationError.TooManyVertices)]
    [InlineData("""{"a":1,"k":[{"t":0,"s":[5]},{"t":179,"s":[100000]}]}""", LottieValidationError.TooManyVertices)]
    [InlineData("""{"a":0,"k":1e300}""", LottieValidationError.TooManyVertices)]
    public void Validate_CountsStarVertices(string points, LottieValidationError expected)
    {
        // У звезды на каждый луч две вершины: внешняя и внутренняя
        Assert.Equal(expected, Validate(LottieSamples.Star(points)));
    }

    [Fact]
    public void Validate_LimitsDashedStrokes()
    {
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.DashedStrokes(LottieAnimationValidator.MaxExpandedDashedStrokes)));
        Assert.Equal(LottieValidationError.TooManyDashedStrokes, Validate(LottieSamples.DashedStrokes(LottieAnimationValidator.MaxExpandedDashedStrokes + 1)));
        // Пустой пунктир Skottie не рисует - это обычная обводка
        Assert.Equal(LottieValidationError.None, Validate(LottieSamples.DashedStrokes(LottieAnimationValidator.MaxExpandedDashedStrokes + 1, emptyDashes: true)));
    }

    [Theory]
    [InlineData(null, LottieValidationError.None)]
    [InlineData("""{"a":0,"k":[0,0]}""", LottieValidationError.None)]
    [InlineData("""{"a":0,"k":[30,30]}""", LottieValidationError.MaskFeather)]
    [InlineData("""{"a":1,"k":[{"t":0,"s":[0,0]},{"t":179,"s":[50,50]}]}""", LottieValidationError.MaskFeather)]
    public void Validate_RejectsMaskFeather(string? feather, LottieValidationError expected)
    {
        Assert.Equal(expected, Validate(LottieSamples.MaskWithFeather(feather)));
    }

    private static LottieValidationError Validate(string json)
    {
        return LottieAnimationValidator.Validate(Encoding.UTF8.GetBytes(json));
    }

    private static byte[] Gunzip(byte[] content)
    {
        using var source = new MemoryStream(content);
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        using var target = new MemoryStream();
        gzip.CopyTo(target);
        return target.ToArray();
    }

    /// <summary>
    ///     Образцы лежат рядом с исходником теста (сборка их никуда не копирует), а если исходников
    ///     по этому пути нет (сборка на другой машине) - ищутся вверх от каталога сборки.
    /// </summary>
    private static string FindSamplesDirectory([CallerFilePath] string sourceFile = "")
    {
        var nearSource = Path.Combine(Path.GetDirectoryName(sourceFile) ?? string.Empty, "Samples", "Bombs");
        if (Directory.Exists(nearSource))
        {
            return nearSource;
        }

        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "Media", "Samples", "Bombs");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("Не найден каталог Media/Samples/Bombs с образцами TGS");
    }
}

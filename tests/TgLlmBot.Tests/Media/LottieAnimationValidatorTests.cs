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

    private static LottieValidationError Validate(string json)
    {
        return LottieAnimationValidator.Validate(Encoding.UTF8.GetBytes(json));
    }
}

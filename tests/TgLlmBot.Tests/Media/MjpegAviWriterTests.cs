using System.Buffers.Binary;
using System.Text;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class MjpegAviWriterTests
{
    [Fact]
    public void Write_ProducesValidRiffAviStructure()
    {
        // Кадры нечётной длины - чтобы проверить выравнивание чанков
        byte[][] frames = [FakeJpeg(101, 1), FakeJpeg(64, 2), FakeJpeg(333, 3)];

        var avi = MjpegAviWriter.Write(frames, 384, 384, TimeSpan.FromSeconds(3));

        Assert.Equal("RIFF", FourCc(avi, 0));
        Assert.Equal((uint) avi.Length - 8, UInt32(avi, 4));
        Assert.Equal("AVI ", FourCc(avi, 8));

        var hdrl = FindList(avi, 12, avi.Length, "hdrl");
        var avih = FindChunk(avi, hdrl.Start, hdrl.End, "avih");
        Assert.Equal(56, avih.Length);
        Assert.Equal(1_000_000u, UInt32(avi, avih.Start)); // dwMicroSecPerFrame = 3 c / 3 кадра
        Assert.Equal(3u, UInt32(avi, avih.Start + 16)); // dwTotalFrames
        Assert.Equal(1u, UInt32(avi, avih.Start + 24)); // dwStreams
        Assert.Equal(384u, UInt32(avi, avih.Start + 32)); // dwWidth
        Assert.Equal(384u, UInt32(avi, avih.Start + 36)); // dwHeight

        var strl = FindList(avi, hdrl.Start, hdrl.End, "strl");
        var strh = FindChunk(avi, strl.Start, strl.End, "strh");
        Assert.Equal(56, strh.Length);
        Assert.Equal("vids", FourCc(avi, strh.Start));
        Assert.Equal("MJPG", FourCc(avi, strh.Start + 4));
        var scale = UInt32(avi, strh.Start + 20);
        var rate = UInt32(avi, strh.Start + 24);
        Assert.Equal(1.0, (double) rate / scale, 9); // три кадра на три секунды
        Assert.Equal(3u, UInt32(avi, strh.Start + 32)); // dwLength

        var strf = FindChunk(avi, strl.Start, strl.End, "strf");
        Assert.Equal(40, strf.Length);
        Assert.Equal(40u, UInt32(avi, strf.Start)); // biSize
        Assert.Equal(384u, UInt32(avi, strf.Start + 4));
        Assert.Equal(384u, UInt32(avi, strf.Start + 8));
        Assert.Equal("MJPG", FourCc(avi, strf.Start + 16)); // biCompression

        var movi = FindList(avi, 12, avi.Length, "movi");
        var moviTypeOffset = movi.Start - 4;
        var chunks = ReadChunks(avi, movi.Start, movi.End);
        Assert.Equal(3, chunks.Count);
        for (var i = 0; i < frames.Length; i++)
        {
            Assert.Equal("00dc", chunks[i].Id);
            Assert.Equal(frames[i], avi[chunks[i].Start..(chunks[i].Start + chunks[i].Length)]);
        }

        var idx1 = FindChunk(avi, 12, avi.Length, "idx1");
        Assert.Equal(16 * frames.Length, idx1.Length);
        for (var i = 0; i < frames.Length; i++)
        {
            var entry = idx1.Start + (16 * i);
            Assert.Equal("00dc", FourCc(avi, entry));
            Assert.Equal(0x10u, UInt32(avi, entry + 4)); // AVIIF_KEYFRAME
            // Смещение - от типа списка 'movi' до заголовка чанка кадра
            Assert.Equal((uint) (chunks[i].Start - 8 - moviTypeOffset), UInt32(avi, entry + 8));
            Assert.Equal((uint) frames[i].Length, UInt32(avi, entry + 12));
        }
    }

    [Theory]
    [InlineData(16, 3000, 16.0 / 3)]
    [InlineData(16, 2000, 8.0)]
    [InlineData(12, 200, 60.0)]
    [InlineData(1, 17, 1000.0 / 17)]
    public void Write_SetsFrameRateToFramesPerDuration(int frameCount, int durationMilliseconds, double expectedFps)
    {
        var frames = Enumerable.Range(0, frameCount).Select(static i => FakeJpeg(50 + i, (byte) i)).ToArray();

        var avi = MjpegAviWriter.Write(frames, 64, 48, TimeSpan.FromMilliseconds(durationMilliseconds));

        var hdrl = FindList(avi, 12, avi.Length, "hdrl");
        var strl = FindList(avi, hdrl.Start, hdrl.End, "strl");
        var strh = FindChunk(avi, strl.Start, strl.End, "strh");
        var scale = UInt32(avi, strh.Start + 20);
        var rate = UInt32(avi, strh.Start + 24);
        Assert.Equal(expectedFps, (double) rate / scale, 6);
        Assert.Equal((uint) frameCount, UInt32(avi, strh.Start + 32));
        var avih = FindChunk(avi, hdrl.Start, hdrl.End, "avih");
        Assert.Equal((uint) frameCount, UInt32(avi, avih.Start + 16));
        Assert.Equal(Math.Round(durationMilliseconds * 1000.0 / frameCount), UInt32(avi, avih.Start));
        var movi = FindList(avi, 12, avi.Length, "movi");
        Assert.Equal(frameCount, ReadChunks(avi, movi.Start, movi.End).Count);
    }

    [Fact]
    public void Write_RejectsInvalidArguments()
    {
        byte[][] frames = [FakeJpeg(10, 1)];

        Assert.Throws<ArgumentOutOfRangeException>(() => MjpegAviWriter.Write([], 10, 10, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentException>(() => MjpegAviWriter.Write([[]], 10, 10, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => MjpegAviWriter.Write(frames, 0, 10, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => MjpegAviWriter.Write(frames, 10, 40_000, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => MjpegAviWriter.Write(frames, 10, 10, TimeSpan.Zero));
    }

    /// <summary>
    ///     Содержимое кадра для структуры AVI значения не имеет - нужны только SOI/EOI по краям.
    /// </summary>
    private static byte[] FakeJpeg(int length, byte fill)
    {
        var frame = Enumerable.Repeat(fill, length).ToArray();
        frame[0] = 0xFF;
        frame[1] = 0xD8;
        frame[^2] = 0xFF;
        frame[^1] = 0xD9;
        return frame;
    }

    private static uint UInt32(byte[] data, int offset)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
    }

    private static string FourCc(byte[] data, int offset)
    {
        return Encoding.ASCII.GetString(data, offset, 4);
    }

    private static List<(string Id, int Start, int Length)> ReadChunks(byte[] data, int start, int end)
    {
        var chunks = new List<(string Id, int Start, int Length)>();
        var position = start;
        while (position + 8 <= end)
        {
            var length = (int) UInt32(data, position + 4);
            chunks.Add((FourCc(data, position), position + 8, length));
            position += 8 + length + (length & 1);
        }

        Assert.Equal(end, position);
        return chunks;
    }

    private static (int Start, int End) FindList(byte[] data, int start, int end, string listType)
    {
        foreach (var chunk in ReadChunks(data, start, end))
        {
            if (chunk.Id is "LIST" && FourCc(data, chunk.Start) == listType)
            {
                return (chunk.Start + 4, chunk.Start + chunk.Length);
            }
        }

        throw new InvalidOperationException($"LIST '{listType}' not found.");
    }

    private static (int Start, int Length) FindChunk(byte[] data, int start, int end, string id)
    {
        var chunk = ReadChunks(data, start, end).Single(x => x.Id == id);
        return (chunk.Start, chunk.Length);
    }
}

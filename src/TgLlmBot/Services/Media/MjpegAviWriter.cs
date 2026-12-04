using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Собирает из кадров JPEG видеофайл Motion JPEG в контейнере AVI.
/// </summary>
/// <remarks>
///     <para>
///         Кадры анимированного стикера (TGS) рисуются у себя, а показать их модели можно только
///         обычным видеофайлом: vLLM с rust-фронтендом не принимает ни кадры через запятую в одном
///         data-url, ни <c>media_io_kwargs</c> с их таймингом - на то и другое он отвечает 400.
///     </para>
///     <para>
///         MJPEG-AVI - самый простой видеоформат, который открывает любой декодер (FFmpeg, OpenCV):
///         каждый кадр - это готовый JPEG, поэтому кодек не нужен, достаточно разложить кадры по
///         RIFF-чанкам. Структура файла:
///         <c>RIFF 'AVI '</c> → <c>LIST 'hdrl'</c> (<c>avih</c> и один поток <c>LIST 'strl'</c>:
///         <c>strh</c> <c>vids</c>/<c>MJPG</c> и <c>strf</c> с BITMAPINFOHEADER) →
///         <c>LIST 'movi'</c> с кадрами в чанках <c>00dc</c> → индекс <c>idx1</c>.
///     </para>
/// </remarks>
public static class MjpegAviWriter
{
    /// <summary>
    ///     Media type AVI для data-url.
    /// </summary>
    public const string MediaType = "video/x-msvideo";

    /// <summary>
    ///     Потолок размера файла: без расширения OpenDML AVI не должен вырастать больше гигабайта.
    /// </summary>
    private const long MaxFileLength = 1024L * 1024 * 1024;

    private const int ChunkHeaderLength = 8;

    private const int MainHeaderLength = 56;

    private const int StreamHeaderLength = 56;

    private const int BitmapInfoHeaderLength = 40;

    private const int IndexEntryLength = 16;

    /// <summary>
    ///     <c>LIST 'hdrl'</c> без своего заголовка: тип списка, <c>avih</c> и <c>LIST 'strl'</c>
    ///     с <c>strh</c> и <c>strf</c>.
    /// </summary>
    private const int HeaderListPayloadLength = 4
                                                + ChunkHeaderLength + MainHeaderLength
                                                + ChunkHeaderLength + 4
                                                + ChunkHeaderLength + StreamHeaderLength
                                                + ChunkHeaderLength + BitmapInfoHeaderLength;

    /// <summary>
    ///     AVIF_HASINDEX | AVIF_ISINTERLEAVED: индекс <c>idx1</c> есть, поток единственный.
    /// </summary>
    private const uint MainHeaderFlags = 0x10 | 0x100;

    /// <summary>
    ///     AVIIF_KEYFRAME: каждый кадр MJPEG самодостаточен.
    /// </summary>
    private const uint KeyFrameFlag = 0x10;

    /// <summary>
    ///     Собирает AVI из кадров одного размера, равномерно распределённых по длительности.
    /// </summary>
    /// <param name="jpegFrames">Кадры JPEG в порядке воспроизведения.</param>
    /// <param name="width">Ширина кадра в пикселях.</param>
    /// <param name="height">Высота кадра в пикселях.</param>
    /// <param name="duration">
    ///     Длительность видео. Частота кадров - число кадров, делённое на длительность: на
    ///     воспроизведении видео длится ровно столько же, сколько исходная анимация.
    /// </param>
    /// <returns>Содержимое файла AVI.</returns>
    public static byte[] Write(IReadOnlyList<byte[]> jpegFrames, int width, int height, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(jpegFrames);
        ArgumentOutOfRangeException.ThrowIfZero(jpegFrames.Count);
        // rcFrame в заголовке потока хранит стороны 16-битными числами
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, short.MaxValue);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, short.MaxValue);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);

        var frameCount = jpegFrames.Count;
        long moviPayloadLength = 4;
        var maxFrameLength = 0;
        foreach (var frame in jpegFrames)
        {
            if (frame is null || frame.Length is 0)
            {
                throw new ArgumentException("Frames must not be null or empty.", nameof(jpegFrames));
            }

            moviPayloadLength += ChunkHeaderLength + Pad(frame.Length);
            maxFrameLength = Math.Max(maxFrameLength, frame.Length);
        }

        var indexPayloadLength = (long) IndexEntryLength * frameCount;
        var riffPayloadLength = 4
                                + ChunkHeaderLength + HeaderListPayloadLength
                                + ChunkHeaderLength + moviPayloadLength
                                + ChunkHeaderLength + indexPayloadLength;
        var fileLength = ChunkHeaderLength + riffPayloadLength;
        if (fileLength > MaxFileLength)
        {
            throw new ArgumentException("Frames do not fit into a plain AVI file.", nameof(jpegFrames));
        }

        var (rate, scale) = ToFrameRate(frameCount, duration);
        var microSecondsPerFrame = ClampToUInt32(Math.Round(duration.TotalMicroseconds / frameCount));
        var maxBytesPerSecond = ClampToUInt32(Math.Ceiling((double) maxFrameLength * rate / scale));

        var buffer = new byte[fileLength];
        var writer = new SpanWriter(buffer);
        writer.WriteFourCc("RIFF"u8);
        writer.WriteUInt32((uint) riffPayloadLength);
        writer.WriteFourCc("AVI "u8);

        writer.WriteFourCc("LIST"u8);
        writer.WriteUInt32(HeaderListPayloadLength);
        writer.WriteFourCc("hdrl"u8);

        // MainAVIHeader
        writer.WriteFourCc("avih"u8);
        writer.WriteUInt32(MainHeaderLength);
        writer.WriteUInt32(microSecondsPerFrame);
        writer.WriteUInt32(maxBytesPerSecond);
        writer.WriteUInt32(0); // dwPaddingGranularity
        writer.WriteUInt32(MainHeaderFlags);
        writer.WriteUInt32((uint) frameCount); // dwTotalFrames
        writer.WriteUInt32(0); // dwInitialFrames
        writer.WriteUInt32(1); // dwStreams
        writer.WriteUInt32((uint) maxFrameLength); // dwSuggestedBufferSize
        writer.WriteUInt32((uint) width);
        writer.WriteUInt32((uint) height);
        writer.WriteZeros(16); // dwReserved[4]

        writer.WriteFourCc("LIST"u8);
        writer.WriteUInt32(4 + ChunkHeaderLength + StreamHeaderLength + ChunkHeaderLength + BitmapInfoHeaderLength);
        writer.WriteFourCc("strl"u8);

        // AVIStreamHeader
        writer.WriteFourCc("strh"u8);
        writer.WriteUInt32(StreamHeaderLength);
        writer.WriteFourCc("vids"u8);
        writer.WriteFourCc("MJPG"u8);
        writer.WriteUInt32(0); // dwFlags
        writer.WriteUInt16(0); // wPriority
        writer.WriteUInt16(0); // wLanguage
        writer.WriteUInt32(0); // dwInitialFrames
        writer.WriteUInt32(scale); // dwScale
        writer.WriteUInt32(rate); // dwRate: кадров в секунду - dwRate / dwScale
        writer.WriteUInt32(0); // dwStart
        writer.WriteUInt32((uint) frameCount); // dwLength
        writer.WriteUInt32((uint) maxFrameLength); // dwSuggestedBufferSize
        writer.WriteUInt32(uint.MaxValue); // dwQuality: качество по умолчанию
        writer.WriteUInt32(0); // dwSampleSize: кадры разного размера
        writer.WriteUInt16(0); // rcFrame.left
        writer.WriteUInt16(0); // rcFrame.top
        writer.WriteUInt16((ushort) width); // rcFrame.right
        writer.WriteUInt16((ushort) height); // rcFrame.bottom

        // BITMAPINFOHEADER
        writer.WriteFourCc("strf"u8);
        writer.WriteUInt32(BitmapInfoHeaderLength);
        writer.WriteUInt32(BitmapInfoHeaderLength); // biSize
        writer.WriteUInt32((uint) width);
        writer.WriteUInt32((uint) height);
        writer.WriteUInt16(1); // biPlanes
        writer.WriteUInt16(24); // biBitCount
        writer.WriteFourCc("MJPG"u8); // biCompression
        writer.WriteUInt32(checked((uint) width * (uint) height * 3)); // biSizeImage
        writer.WriteUInt32(0); // biXPelsPerMeter
        writer.WriteUInt32(0); // biYPelsPerMeter
        writer.WriteUInt32(0); // biClrUsed
        writer.WriteUInt32(0); // biClrImportant

        writer.WriteFourCc("LIST"u8);
        writer.WriteUInt32((uint) moviPayloadLength);
        var moviTypePosition = writer.Position;
        writer.WriteFourCc("movi"u8);
        // Смещения кадров для индекса - от начала типа списка 'movi', как принято в idx1
        var frameOffsets = new uint[frameCount];
        for (var i = 0; i < frameCount; i++)
        {
            var frame = jpegFrames[i];
            frameOffsets[i] = (uint) (writer.Position - moviTypePosition);
            writer.WriteFourCc("00dc"u8);
            writer.WriteUInt32((uint) frame.Length);
            writer.WriteBytes(frame);
            // Чанки RIFF выравниваются по чётной границе: байт выравнивания в размер чанка не входит
            writer.WriteZeros(Pad(frame.Length) - frame.Length);
        }

        writer.WriteFourCc("idx1"u8);
        writer.WriteUInt32((uint) indexPayloadLength);
        for (var i = 0; i < frameCount; i++)
        {
            writer.WriteFourCc("00dc"u8);
            writer.WriteUInt32(KeyFrameFlag);
            writer.WriteUInt32(frameOffsets[i]);
            writer.WriteUInt32((uint) jpegFrames[i].Length);
        }

        return buffer;
    }

    /// <summary>
    ///     Частота кадров в виде дроби dwRate / dwScale: число кадров на длительность в микросекундах,
    ///     сокращённое и при необходимости ужатое до 32 бит.
    /// </summary>
    private static (uint Rate, uint Scale) ToFrameRate(int frameCount, TimeSpan duration)
    {
        var rate = (ulong) frameCount * 1_000_000UL;
        var scale = (ulong) Math.Max(1L, (long) Math.Round(duration.TotalMicroseconds));
        var divisor = GreatestCommonDivisor(rate, scale);
        rate /= divisor;
        scale /= divisor;
        while (rate > uint.MaxValue || scale > uint.MaxValue)
        {
            rate = Math.Max(1UL, rate >> 1);
            scale = Math.Max(1UL, scale >> 1);
        }

        return ((uint) rate, (uint) scale);
    }

    private static ulong GreatestCommonDivisor(ulong left, ulong right)
    {
        while (right is not 0)
        {
            (left, right) = (right, left % right);
        }

        return left;
    }

    private static uint ClampToUInt32(double value)
    {
        return (uint) Math.Clamp(value, 1d, uint.MaxValue);
    }

    private static int Pad(int length)
    {
        return length + (length & 1);
    }

    /// <summary>
    ///     Последовательная запись little-endian значений в заранее выделенный буфер.
    /// </summary>
    private ref struct SpanWriter
    {
        private readonly Span<byte> _buffer;

        public SpanWriter(Span<byte> buffer)
        {
            _buffer = buffer;
            Position = 0;
        }

        public int Position { get; private set; }

        public void WriteFourCc(ReadOnlySpan<byte> fourCc)
        {
            fourCc[..4].CopyTo(_buffer[Position..]);
            Position += 4;
        }

        public void WriteUInt32(uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(_buffer[Position..], value);
            Position += 4;
        }

        public void WriteUInt16(ushort value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(_buffer[Position..], value);
            Position += 2;
        }

        public void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            bytes.CopyTo(_buffer[Position..]);
            Position += bytes.Length;
        }

        public void WriteZeros(int count)
        {
            _buffer.Slice(Position, count).Clear();
            Position += count;
        }
    }
}

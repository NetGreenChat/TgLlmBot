using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Дочерний процесс отрисовки анимированных стикеров: читает Lottie-JSON из stdin, пишет
///     кадры в stdout.
/// </summary>
/// <remarks>
///     <para>
///         Skottie - нативный код, и вредная анимация в нём может съесть гигабайты памяти, часами
///         рисовать один кадр или уронить процесс, а прервать или ограничить его изнутри нечем:
///         проверка анимации (<see cref="LottieAnimationValidator" />) отсекает известные
///         дорогие конструкции, но не всё, что Skottie умеет рисовать. Поэтому рисует отдельный
///         процесс того же приложения, запущенный с ключом <see cref="CommandLineSwitch" />. Бот
///         убивает его, как только тот выйдет из бюджета времени или памяти
///         (<see cref="DefaultAnimatedStickerRenderer" />), а его падение бота не задевает.
///     </para>
///     <para>
///         Обмен простой: в stdin - JSON анимации целиком, в stdout - кадры в двоичном виде
///         (<see cref="WriteResponse" />), исход - в коде завершения. Процесс того же
///         приложения запускается так же, как запущено оно само: через <c>dotnet</c> с путём к
///         сборке (так в Docker-образе и в тестах) или через собственный исполняемый файл.
///     </para>
/// </remarks>
public static class AnimatedStickerRenderWorker
{
    /// <summary>
    ///     Ключ командной строки, с которым приложение работает дочерним процессом отрисовки.
    /// </summary>
    public const string CommandLineSwitch = "--render-animated-sticker";

    /// <summary>
    ///     Предохранитель от gzip-бомбы: у Telegram TGS не больше 64 КБ, что разворачивается
    ///     в единицы мегабайт JSON.
    /// </summary>
    public const int MaxLottieJsonBytes = 8 * 1024 * 1024;

    /// <summary>
    ///     Кадры нарисованы и записаны в stdout.
    /// </summary>
    public const int RenderedExitCode = 0;

    /// <summary>
    ///     Непредвиденная ошибка - например, нет нативной библиотеки Skia.
    /// </summary>
    public const int FailedExitCode = 1;

    /// <summary>
    ///     Вход пустой или больше <see cref="MaxLottieJsonBytes" />.
    /// </summary>
    public const int InvalidInputExitCode = 2;

    /// <summary>
    ///     Анимация не прошла проверку.
    /// </summary>
    public const int RejectedExitCode = 3;

    /// <summary>
    ///     Skottie не разобрал анимацию.
    /// </summary>
    public const int NotParsedExitCode = 4;

    /// <summary>
    ///     Анимация не нарисовала ничего видимого.
    /// </summary>
    public const int BlankExitCode = 5;

    /// <summary>
    ///     Потолок ответа: восемь кадров JPEG 384x384 весят десятки килобайт.
    /// </summary>
    public const int MaxResponseBytes = 8 * 1024 * 1024;

    private const int ProtocolVersion = 1;

    private const int MaxFrameBytes = 2 * 1024 * 1024;

    /// <summary>
    ///     Сигнатура, версия, ширина и высота кадра, частота кадров, число кадров и длительность
    ///     исходника, число кадров в ответе.
    /// </summary>
    private const int HeaderLength = 4 + 4 + 4 + 4 + 8 + 4 + 8 + 4;

    /// <summary>
    ///     Номер кадра в исходнике и длина JPEG.
    /// </summary>
    private const int FrameHeaderLength = 4 + 4;

    private static ReadOnlySpan<byte> Signature => "TGSF"u8;

    /// <summary>
    ///     Запущено ли приложение дочерним процессом отрисовки.
    /// </summary>
    public static bool IsWorkerInvocation(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args is [CommandLineSwitch];
    }

    /// <summary>
    ///     Работает дочерним процессом отрисовки на стандартных потоках текущего процесса.
    /// </summary>
    /// <returns>Код завершения процесса.</returns>
    public static int RunInCurrentProcess()
    {
        // При нехватке памяти пусть ядро первым убьёт отрисовку, а не бота
        PreferForOutOfMemoryKill();
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        return Run(input, output, Console.Error);
    }

    /// <summary>
    ///     Читает Lottie-JSON из <paramref name="input" />, проверяет и рисует его, пишет кадры
    ///     в <paramref name="output" />.
    /// </summary>
    /// <returns>Код завершения: <see cref="RenderedExitCode" /> либо код причины, по которой кадров нет.</returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    public static int Run(Stream input, Stream output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        try
        {
            var json = ReadInput(input);
            if (json is null)
            {
                return InvalidInputExitCode;
            }

            // Бот проверяет анимацию сам, но рисовать непроверенное этот процесс не станет ни для кого
            if (LottieAnimationValidator.Validate(json) is not LottieValidationError.None)
            {
                return RejectedExitCode;
            }

            var result = LottieFrameRenderer.Render(json);
            switch (result.Status)
            {
                case LottieRenderStatus.NotParsed:
                    return NotParsedExitCode;
                case LottieRenderStatus.Blank:
                    return BlankExitCode;
            }

            WriteResponse(output, result.Animation ?? throw new InvalidOperationException("Rendered animation has no frames."));
            output.Flush();
            return RenderedExitCode;
        }
        catch (Exception ex)
        {
            error.WriteLine(ex.ToString());
            return FailedExitCode;
        }
    }

    /// <summary>
    ///     Как запустить дочерний процесс отрисовки - так же, как запущено само приложение.
    /// </summary>
    /// <returns>Параметры запуска либо <see langword="null" />, если запустить его нечем.</returns>
    public static ProcessStartInfo? CreateStartInfo()
    {
        var assemblyPath = typeof(AnimatedStickerRenderWorker).Assembly.Location;
        if (string.IsNullOrEmpty(assemblyPath))
        {
            // Приложение опубликовано одним файлом: сборки на диске нет
            return null;
        }

        // Исполняемый файл приложения называется как сборка, только без .dll (на Windows - .exe).
        // Расширение отрезается по имени сборки: у чужого процесса вроде TgLlmBot.Tests
        // "расширение" тоже найдётся
        var appHost = Path.Combine(
            Path.GetDirectoryName(assemblyPath) ?? string.Empty,
            Path.GetFileNameWithoutExtension(assemblyPath) + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
        var processPath = Environment.ProcessPath;
        string fileName;
        bool passAssembly;
        if (processPath is not null && IsDotnetHost(processPath))
        {
            // dotnet TgLlmBot.dll - так приложение запускается в Docker-образе
            fileName = processPath;
            passAssembly = true;
        }
        else if (string.Equals(processPath, appHost, StringComparison.Ordinal))
        {
            // Собственный исполняемый файл приложения
            fileName = appHost;
            passAssembly = false;
        }
        else if (FindDotnetHost() is { } dotnetHost)
        {
            // Сборку загрузил чужой процесс (например, тесты): у него и dotnet, и сборка свои
            fileName = dotnetHost;
            passAssembly = true;
        }
        else if (File.Exists(appHost))
        {
            // Самодостаточная публикация: dotnet нет, а исполняемый файл приложения лежит рядом
            fileName = appHost;
            passAssembly = false;
        }
        else
        {
            return null;
        }

        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (passAssembly)
        {
            startInfo.ArgumentList.Add(assemblyPath);
        }

        startInfo.ArgumentList.Add(CommandLineSwitch);
        // Серверный сборщик мусора заводит кучу на каждое ядро - отрисовке это ни к чему
        startInfo.Environment["DOTNET_gcServer"] = "0";
        return startInfo;
    }

    /// <summary>
    ///     Пишет кадры в двоичном виде: заголовок с таймингом исходника, затем кадры JPEG.
    /// </summary>
    public static void WriteResponse(Stream output, RenderedAnimation animation)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(animation);
        Span<byte> header = stackalloc byte[HeaderLength];
        Signature.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], ProtocolVersion);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], animation.FrameWidth);
        BinaryPrimitives.WriteInt32LittleEndian(header[12..], animation.FrameHeight);
        BinaryPrimitives.WriteDoubleLittleEndian(header[16..], animation.SourceFps);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], animation.SourceFrameCount);
        BinaryPrimitives.WriteInt64LittleEndian(header[28..], animation.SourceDuration.Ticks);
        BinaryPrimitives.WriteInt32LittleEndian(header[36..], animation.Frames.Length);
        output.Write(header);
        Span<byte> frameHeader = stackalloc byte[FrameHeaderLength];
        for (var i = 0; i < animation.Frames.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(frameHeader, animation.SourceFrameIndices[i]);
            BinaryPrimitives.WriteInt32LittleEndian(frameHeader[4..], animation.Frames[i].Length);
            output.Write(frameHeader);
            output.Write(animation.Frames[i]);
        }
    }

    /// <summary>
    ///     Разбирает ответ дочернего процесса. Ему доверяется не больше, чем любому входу: каждая
    ///     длина и каждое число проверяются.
    /// </summary>
    /// <returns>Кадры с таймингом исходника либо <see langword="null" />, если ответ не похож на правду.</returns>
    public static RenderedAnimation? ReadResponse(ReadOnlySpan<byte> response)
    {
        if (response.Length < HeaderLength || !response.StartsWith(Signature)
                                            || BinaryPrimitives.ReadInt32LittleEndian(response[4..]) != ProtocolVersion)
        {
            return null;
        }

        var frameWidth = BinaryPrimitives.ReadInt32LittleEndian(response[8..]);
        var frameHeight = BinaryPrimitives.ReadInt32LittleEndian(response[12..]);
        var sourceFps = BinaryPrimitives.ReadDoubleLittleEndian(response[16..]);
        var sourceFrameCount = BinaryPrimitives.ReadInt32LittleEndian(response[24..]);
        var durationTicks = BinaryPrimitives.ReadInt64LittleEndian(response[28..]);
        var frameCount = BinaryPrimitives.ReadInt32LittleEndian(response[36..]);
        if (frameWidth is not LottieFrameRenderer.FrameSize
            || frameHeight is not LottieFrameRenderer.FrameSize
            || !double.IsFinite(sourceFps) || sourceFps <= 0
            || frameCount is < 1 or > LottieFrameRenderer.MaxFrames
            || sourceFrameCount < frameCount
            || durationTicks <= 0 || durationTicks > TimeSpan.TicksPerHour)
        {
            return null;
        }

        var frames = new byte[frameCount][];
        var frameIndices = new int[frameCount];
        var position = HeaderLength;
        for (var i = 0; i < frameCount; i++)
        {
            if (response.Length - position < FrameHeaderLength)
            {
                return null;
            }

            var frameIndex = BinaryPrimitives.ReadInt32LittleEndian(response[position..]);
            var length = BinaryPrimitives.ReadInt32LittleEndian(response[(position + 4)..]);
            position += FrameHeaderLength;
            if (frameIndex < 0 || frameIndex >= sourceFrameCount
                               || length is < 3 or > MaxFrameBytes
                               || response.Length - position < length
                               // Каждый кадр - JPEG
                               || response[position] is not 0xFF || response[position + 1] is not 0xD8 || response[position + 2] is not 0xFF)
            {
                return null;
            }

            frameIndices[i] = frameIndex;
            frames[i] = response.Slice(position, length).ToArray();
            position += length;
        }

        if (position != response.Length)
        {
            return null;
        }

        return new(frames, frameWidth, frameHeight, sourceFps, frameIndices, sourceFrameCount, TimeSpan.FromTicks(durationTicks));
    }

    /// <summary>
    ///     Читает вход целиком, но не больше <see cref="MaxLottieJsonBytes" />.
    /// </summary>
    private static byte[]? ReadInput(Stream input)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = input.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > MaxLottieJsonBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.Length is 0 ? null : buffer.ToArray();
    }

    /// <summary>
    ///     Просит ядро Linux при нехватке памяти убивать этот процесс первым. Повысить себе этот
    ///     приоритет процесс вправе и без привилегий; где так нельзя - не страшно, бот и так убьёт
    ///     отрисовку, вышедшую за потолок памяти.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types")]
    private static void PreferForOutOfMemoryKill()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            File.WriteAllText("/proc/self/oom_score_adj", "1000");
        }
        catch (Exception)
        {
            // best effort
        }
    }

    private static bool IsDotnetHost(string processPath)
    {
        return string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     <c>dotnet</c> той установки, из которой загружен рантайм: он лежит тремя уровнями выше
    ///     каталога <c>shared/Microsoft.NETCore.App/&lt;версия&gt;</c>.
    /// </summary>
    private static string? FindDotnetHost()
    {
        var runtimeDirectory = RuntimeEnvironment.GetRuntimeDirectory();
        if (string.IsNullOrEmpty(runtimeDirectory))
        {
            return null;
        }

        var host = Path.GetFullPath(Path.Combine(runtimeDirectory, "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
        return File.Exists(host) ? host : null;
    }
}

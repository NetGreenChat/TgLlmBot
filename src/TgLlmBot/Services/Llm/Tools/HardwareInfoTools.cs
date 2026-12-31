using System;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using TgLlmBot.Configuration.TypedConfiguration.Tools;

namespace TgLlmBot.Services.Llm.Tools;

/// <summary>
///     Инструменты, по которым модель отвечает на вопросы о железе: на чём запущен сам бот и на чём
///     работает она сама. Отвечают готовым описанием из настроек.
/// </summary>
/// <remarks>
///     Описание написано в настройках, а не собирается на месте: изнутри контейнера бот видит чужое
///     железо лишь отчасти, а про машину с моделью не знает ничего, кроме адреса.
/// </remarks>
public static class HardwareInfoTools
{
    public const string BotToolName = "get_bot_hardware_info";

    public const string InferenceToolName = "get_inference_hardware_info";

    public const string BotToolHelp =
        "Возвращает описание машины, на которой запущен сам бот - программа, которая сидит в Telegram и ходит с сообщениями к языковой модели: процессор, память, диск, операционная система. "
        + "Сама языковая модель может работать на другой машине, о ней здесь ничего нет. "
        + "Используй этот инструмент, если пользователь спрашивает, на каком железе, компьютере или сервере ты работаешь.";

    public const string InferenceToolHelp =
        "Возвращает описание машины, на которой работает инференс-движок и твоя языковая модель: видеокарты, процессор, память, диск, операционная система. "
        + "Используй этот инструмент, если пользователь спрашивает, на каком железе, каких видеокартах или каком сервере ты работаешь или где запущена модель.";

    /// <summary>
    ///     Ключ, под которым зарегистрированы оба инструмента. Выключенных среди них нет.
    /// </summary>
    public const string ToolsServiceKey = "hardware-info-tools";

    /// <summary>
    ///     Регистрирует включённые инструменты.
    /// </summary>
    public static IServiceCollection AddHardwareInfoTools(this IServiceCollection services, ToolsConfiguration tools)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(tools);
        AddTool(services, tools.BotHardware, BotToolName, BotToolHelp);
        AddTool(services, tools.InferenceHardware, InferenceToolName, InferenceToolHelp);
        return services;
    }

    private static void AddTool(IServiceCollection services, HardwareInfoToolConfiguration? tool, string name, string help)
    {
        if (tool is not null)
        {
            services.AddKeyedSingleton<AIFunction>(ToolsServiceKey, AIFunctionFactory.Create(() => tool.Description, name, help));
        }
    }
}

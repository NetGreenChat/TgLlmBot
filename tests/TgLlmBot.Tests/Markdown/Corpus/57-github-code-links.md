## Ссылки на исходники

### WebApplication

[`src/Http/Http.Extensions/src/WebApplication.cs`](https://github.com/dotnet/aspnetcore/blob/main/src/Http/Http.Extensions/src/WebApplication.cs)

Минимальная реализация `IHost` и `IApplicationBuilder`, которая объединяет хостинг, DI и middleware в одну модель — точка входа для modern minimal APIs.

### WebApplicationBuilder

[`src/Http/Http.Extensions/src/WebApplicationBuilder.cs`](https://github.com/dotnet/aspnetcore/blob/main/src/Http/Http.Extensions/src/WebApplicationBuilder.cs)

Фасад для конфигурации сервисов, логгирования и настроек Kestrel до билда `WebApplication`.

### HostingApplication

[`src/Hosting/Hosting/src/HostingApplication.cs`](https://github.com/dotnet/aspnetcore/blob/main/src/Hosting/Hosting/src/HostingApplication.cs)

Обработчик HTTP-запросов внутри generic-хоста: связывает pipeline из `IStartupFilter` с `IWebHostEnvironment` и управляет жизненным циклом запроса.

### KestrelServer

[`src/Servers/Kestrel/Core/src/KestrelServer.cs`](https://github.com/dotnet/aspnetcore/blob/main/src/Servers/Kestrel/Core/src/KestrelServer.cs)

Реализация `IServer` — кроссплатформенный высокопроизводительный HTTP-сервер на основе `SocketTransport`, принимающий соединения и передающий их в `HostingApplication`.

---

## Сводная таблица

| Класс | Файл | Назначение |
|---|---|---|
| `WebApplication` | [`WebApplication.cs`](https://github.com/dotnet/aspnetcore/blob/main/src/Http/Http.Extensions/src/WebApplication.cs) | Объединяет хост, DI и middleware в единую модель приложения |
| `WebApplicationBuilder` | [`WebApplicationBuilder.cs`](https://github.com/dotnet/aspnetcore/blob/main/src/Http/Http.Extensions/src/WebApplicationBuilder.cs) | Fluent-API для настройки сервисов и окружения до старта приложения |
| `HostingApplication` | [`HostingApplication.cs`](https://github.com/dotnet/aspnetcore/blob/main/src/Hosting/Hosting/src/HostingApplication.cs) | Обработчик запросов generic-хоста, связывающий middleware-конвейер с окружением |
| `KestrelServer` | [`KestrelServer.cs`](https://github.com/dotnet/aspnetcore/blob/main/src/Servers/Kestrel/Core/src/KestrelServer.cs) | Кроссплатформенный HTTP-сервер, принимающий соединения на уровне сокетов |
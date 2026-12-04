# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Сначала только то, что нужно для restore: слой с пакетами переиспользуется,
# пока не поменялись зависимости
COPY global.json Directory.Build.props .editorconfig ./
COPY src/TgLlmBot/TgLlmBot.csproj src/TgLlmBot/
RUN dotnet restore src/TgLlmBot/TgLlmBot.csproj

COPY src/ src/
RUN dotnet publish src/TgLlmBot/TgLlmBot.csproj --configuration Release --no-restore --output /app

# Бот - фоновый сервис без HTTP, ASP.NET в рантайме не нужен. Нативные библиотеки SkiaSharp
# для Linux приезжают в публикации (SkiaSharp.NativeAssets.Linux.NoDependencies)
FROM mcr.microsoft.com/dotnet/runtime:11.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
ENTRYPOINT ["dotnet", "TgLlmBot.dll"]

# TgLlmBot

Telegram-бот для групповых чатов: отвечает участникам с помощью LLM через OpenAI-совместимый API
(vLLM, LM Studio, OpenRouter и т. п.).

## Возможности

- Работает только в чатах из белого списка `Telegram:AllowedChatIds`.
- Отзывается на префикс с именем бота (`Telegram:BotName`, по умолчанию «Альфа»), на упоминание через @
  и на ответ на своё сообщение. В личке префикс не нужен.
- Хранит историю каждого чата отдельно в PostgreSQL. В контекст уходят последние сообщения и цепочка реплаев:
  не меньше 200 сообщений (или ~30 000 символов) и не больше 300 (~45 000).
- Видит картинки, альбомы, стикеры, гифки, видео и кружки, если это умеет модель
  (`Llm:Capabilities:Image`, `Llm:Capabilities:Video`).
- Анимированные стикеры (TGS) отрисовывает сам и показывает модели как видео.
- Звук не слушает: голосовые, аудио и документы описывает модели по метаданным (имя, длительность, размер).
- Вложения распознаёт в фоне и кэширует описания, поэтому спросить про картинку можно и позже.
- Файлы больше 20 МБ не скачивает: это ограничение Bot API.
- С vLLM и логит-процессором из [`tools/vllm-cjk-guard`](tools/vllm-cjk-guard/) (`Llm:CjkGuard=true`) не пускает
  в русские ответы случайные китайские слова. Перевести на китайский или разобрать иероглифы по-прежнему можно.
- Переводит Markdown из ответа модели в MarkdownV2 Telegram. Длинный ответ отправляет частями с паузой в 1 секунду.
- Держит на каждый чат очередь до 200 запросов. Если очередь полна, новые запросы отбрасываются.
- Подключает инструменты через MCP: GitHub (только read-only) и поиск Exa. Каждый включается через
  `Mcp:<Имя>:Enabled`.

## Команды

- `!help`, `!ping`, `!model`, `!repo`: справка, проверка связи, текущая модель с эндпоинтом, ссылка на исходники.
- `!sticker <имя>`: отправить стикер из встроенного набора (`alz`, `hands`, `no`, `stop`).
- `!usage`: расход API-ключа. Есть только при `Llm:IsPaid=true`.
- `!chat_role <текст>`, `!chat_role_show`, `!chat_role_reset`: системный промпт всего чата. Менять его могут
  только админы.
- `!personal_role <текст>`, `!personal_role_show`, `!personal_role_reset`: личный промпт, он приоритетнее чатового.
- `!set_limit <N|off>` (реплаем на сообщение участника) и `!set_chat_limit <N|off>`: дневной лимит сообщений
  для одного участника или для всех. Только для админов.

## Запуск в Docker

1. `cp .env.example .env`, затем заполнить токен бота, id чатов, эндпоинт, ключ и модель LLM.
2. `docker compose up -d --build`: поднимет PostgreSQL 18 и бота.

- Миграции базы применяются при старте.
- Если на старте недоступен Postgres или включённый MCP, бот завершается, а compose перезапускает его.

## Локальный запуск

- Нужны .NET SDK 11 (точная версия в `global.json`) и PostgreSQL, например
  `docker run -d -e POSTGRES_PASSWORD=postgres -p 5432:5432 postgres:18`.
- Настройки по умолчанию лежат в `src/TgLlmBot/appsettings.json`.
- Секреты задаются через user secrets (`dotnet user-secrets set "Telegram:BotToken" "<токен>" --project src/TgLlmBot`)
  или переменные окружения (`Telegram__BotToken`, `Llm__ApiKey` и т. д.).
- Запуск: `dotnet run --project src/TgLlmBot`.

## Разработка

- Сборка: `dotnet build TgLlmBot.slnx`. Предупреждения анализаторов считаются ошибками.
- Тесты: `dotnet test --solution TgLlmBot.slnx` (xUnit v3 на Microsoft.Testing.Platform).
- Миграции: `dotnet tool restore`, затем `dotnet ef migrations add <Имя> --project src/TgLlmBot`.
- CI в GitHub Actions: сборка, проверка соответствия миграций модели, тесты с покрытием и сборка Docker-образа.

## Стек

- .NET 11, Telegram.Bot, Microsoft.Extensions.AI и OpenAI SDK, ModelContextProtocol.
- EF Core и Npgsql, SkiaSharp (Skottie), Markdig.

## Лицензия

- MIT, см. [LICENSE](LICENSE).

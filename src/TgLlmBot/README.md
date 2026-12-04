## Запуск в Docker

В корне репозитория лежат `Dockerfile` и `docker-compose.yml`: Postgres 18 и бот с политикой
перезапуска `unless-stopped` (бот завершается, если на старте недоступны Postgres или включённый MCP,
и поднимается снова).

```bash
cp .env.example .env
```

Заполните `.env` (токен бота, разрешённые чаты, эндпоинт и модель LLM), затем:

```bash
docker compose up -d --build
```

Миграции базы применяются при старте бота.

## Postgres docker

```bash
docker run -d -e POSTGRES_PASSWORD=postgres -p 5432:5432 postgres:18
```

Connection string

```text
Host=localhost;Port=5432;Database=tgbot;Username=postgres;Password=postgres;
```

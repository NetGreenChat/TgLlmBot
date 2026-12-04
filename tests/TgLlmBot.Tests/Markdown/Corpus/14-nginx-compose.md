# Nginx + App + PostgreSQL: Reverse Proxy

## Структура проекта

```
project/
├── docker-compose.yml
├── nginx/
│   └── nginx.conf
└── app/
    ├── Dockerfile
    └── ...
```

---

## `nginx/nginx.conf`

```nginx
# Определяем upstream — группу бэкенд-серверов
upstream app_backend {
    # Имя сервиса в docker-compose автоматически резолвится в IP
    server app:3000;

    # Можно добавить балансировку:
    # least_conn;
    # server app2:3000;
}

server {
    listen 80;
    server_name localhost;

    # Логирование
    access_log /var/log/nginx/access.log;
    error_log  /var/log/nginx/error.log;

    # Проксирование всех запросов на бэкенд
    location / {
        proxy_pass http://app_backend;

        # Заголовки для корректной работы за прокси
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;

        # Таймауты
        proxy_connect_timeout 60s;
        proxy_read_timeout    60s;
    }

    # Статика — отдаётся напрямую nginx, минуя app
    location /static/ {
        alias /var/www/static/;
        expires 30d;
    }
}
```

**Ключевые моменты:**
- `upstream` — позволяет легко добавить несколько инстансов приложения
- `proxy_set_header` — без них приложение не узнает реальный IP клиента
- Статика отдаётся nginx напрямую — это быстрее

---

## `docker-compose.yml`

```yaml
services:
  # --- PostgreSQL ---
  db:
    image: postgres:16-alpine
    environment:
      POSTGRES_DB: myapp
      POSTGRES_USER: myapp
      POSTGRES_PASSWORD: ${DB_PASSWORD:-secret}  # из .env или дефолт
    volumes:
      - pgdata:/var/lib/postgresql/data  # данные переживают перезапуск
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U myapp"]
      interval: 5s
      retries: 5
    # Порт НЕ проброшен наружу — доступен только из docker-сети
    # ports:
    #   - "5432:5432"

  # --- Приложение ---
  app:
    build: ./app
    environment:
      DATABASE_URL: postgres://myapp:${DB_PASSWORD:-secret}@db:5432/myapp
      #                                     ^^^ имя сервиса db
    depends_on:
      db:
        condition: service_healthy  # ждём пока postgres реально готов
    # Порт не наружу — наружу смотрит только nginx

  # --- Nginx (reverse proxy) ---
  nginx:
    image: nginx:alpine
    ports:
      - "80:80"          # единственная точка входа
      - "443:443"        # для HTTPS (если нужен)
    volumes:
      - ./nginx/nginx.conf:/etc/nginx/conf.d/default.conf:ro
    depends_on:
      - app

volumes:
  pgdata:               # named volume для данных postgres
```

---

## Пояснения

**Поток запроса:**
```
Клиент → nginx:80 → app:3000 → postgres:5432
```

**Почему так:**

| Решение | Зачем |
|---------|-------|
| Порт 5432 не проброшен | БД недоступна извне, только из docker-сети |
| `depends_on` + `healthcheck` | App не стартанёт, пока postgres не готов принимать соединения |
| Named volume `pgdata` | Данные не теряются при `docker compose down` |
| `:ro` для конфига nginx | Конфиг только для чтения — защита от случайной записи |
| `app:3000` в nginx.conf | Docker DNS резолвит имя сервиса `app` в внутренний IP |

**Запуск:**
```bash
echo "DB_PASSWORD=mypassword" > .env
docker compose up -d
```

**Для продакшена** дополнительно: добавить SSL-сертификаты, rate limiting в nginx (`limit_req`), и вынести секреты в `docker secrets` или vault.
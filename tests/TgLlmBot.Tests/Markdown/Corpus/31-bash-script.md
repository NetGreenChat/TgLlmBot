# Bash-скрипт резервного копирования PostgreSQL с ротацией

```bash
#!/usr/bin/env bash
set -euo pipefail

# --- Настройки ---
DB_NAME="mydatabase"
DB_USER="postgres"
BACKUP_DIR="/var/backups/postgres"
RETENTION_DAYS=7
TIMESTAMP=$(date +%Y%m%d_%H%M%S)
BACKUP_FILE="${BACKUP_DIR}/${DB_NAME}_${TIMESTAMP}.dump"

# --- Подготовка ---
mkdir -p "$BACKUP_DIR"

# --- Бэкап ---
pg_dump -U "$DB_USER" -Fc "$DB_NAME" -f "$BACKUP_FILE"

echo "Бэкап создан: $BACKUP_FILE"

# --- Ротация (удаление старых копий) ---
find "$BACKUP_DIR" -name "${DB_NAME}_*.dump" -mtime +"$RETENTION_DAYS" -delete

echo "Ротация выполнена: удалены файлы старше ${RETENTION_DAYS} дней"
```

## Пояснение ключевых строк

- **`set -euo pipefail`** — строгий режим: ошибка прерывает выполнение (`-e`), необъявленные переменные вызывают ошибку (`-u`), ошибка в любой части пайплайна фоллбэкает (`-o pipefail`).

- **`pg_dump -U "$DB_USER" -Fc "$DB_NAME" -f "$BACKUP_FILE"`** — `pg_dump` создаёт логический дамп; флаг `-Fc` даёт кастомный формат (сжатый, поддерживает параллельное восстановление через `pg_restore`).

- **`TIMESTAMP=$(date +%Y%m%d_%H%M%S)`** — метка времени в имени файла, чтобы бэкапы не перезаписывали друг друга и сортировались хронологически.

- **`find ... -mtime +"$RETENTION_DAYS" -delete`** — находит файлы старше N дней и удаляет их; это и есть ротация.

- **`mkdir -p "$BACKUP_DIR"`** — создаёт директорию, если её ещё нет; `-p` не ругается, если она уже существует.

## Рекомендации по запуску

Добавьте в crontab (например, каждый ночь в 03:00):

```
0 3 * * * /path/to/backup.sh >> /var/log/pg_backup.log 2>&1
```

Если нужно сжимать дополнительно или отправлять на удалённый сервер (rsync, S3) — скажите, дополню.
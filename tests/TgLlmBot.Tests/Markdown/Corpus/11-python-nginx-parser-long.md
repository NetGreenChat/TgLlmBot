```python
#!/usr/bin/env python3
"""Парсер логов nginx с подсчётом статистики.

Поддерживает формат combined log_format nginx.
Возвращает статистику по запросам, IP, статус-кодам, User-Agent и пр.

Использование:
    python parse_nginx.py access.log --top 10
    python parse_nginx.py access.log --format json --output stats.json
"""

import argparse
import json
import re
import sys
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path
from typing import Iterator, Optional


LOG_PATTERN = re.compile(
    r'(?P<remote_addr>\S+)\s+'
    r'(?P<remote_user>\S+)\s+'
    r'\[(?P<time_local>[^\]]+)\]\s+'
    r'"(?P<method>\S+)\s+(?P<path>\S+)\s+(?P<protocol>[^"]+)"\s+'
    r'(?P<status>\d{3})\s+'
    r'(?P<body_bytes_sent>\d+|-)\s+'
    r'"(?P<http_referer>[^"]*)"\s+'
    r'"(?P<http_user_agent>[^"]*)"'
)

TIME_FORMAT = "%d/%b/%Y:%H:%M:%S %z"


@dataclass
class LogEntry:
    """Одна строка лога nginx, разобранная на поля."""

    remote_addr: str
    remote_user: str
    time_local: datetime
    method: str
    path: str
    protocol: str
    status: int
    body_bytes_sent: int
    http_referer: str
    http_user_agent: str

    @classmethod
    def parse(cls, line: str) -> Optional["LogEntry"]:
        """Парсит одну строку лога и возвращает LogEntry или None."""
        match = LOG_PATTERN.match(line)
        if not match:
            return None

        body_raw = match.group("body_bytes_sent")
        body_bytes = 0 if body_raw == "-" else int(body_raw)

        try:
            ts = datetime.strptime(match.group("time_local"), TIME_FORMAT)
        except ValueError:
            ts = datetime.min

        return cls(
            remote_addr=match.group("remote_addr"),
            remote_user=match.group("remote_user"),
            time_local=ts,
            method=match.group("method"),
            path=match.group("path"),
            protocol=match.group("protocol"),
            status=int(match.group("status")),
            body_bytes_sent=body_bytes,
            http_referer=match.group("http_referer"),
            http_user_agent=match.group("http_user_agent"),
        )


class NginxLogParser:
    """Потоковый парсер файлов логов nginx."""

    def __init__(self, filepath: str, skip_errors: bool = True):
        """Инициализация парсера.

        Args:
            filepath: Путь к файлу лога.
            skip_errors: Пропускать нераспознанные строки.
        """
        self.filepath = Path(filepath)
        self.skip_errors = skip_errors
        self._total_lines = 0
        self._parse_errors = 0

    def __enter__(self):
        return self

    def __exit__(self, exc_type, exc_val, exc_tb):
        return False

    @property
    def total_lines(self) -> int:
        """Количество обработанных строк."""
        return self._total_lines

    @property
    def parse_errors(self) -> int:
        """Количество строк с ошибками парсинга."""
        return self._parse_errors

    def entries(self) -> Iterator[LogEntry]:
        """Генерирует LogEntry из файла построчно."""
        with open(self.filepath, "r", encoding="utf-8", errors="replace") as f:
            for line in f:
                line = line.strip()
                if not line:
                    continue
                self._total_lines += 1
                entry = LogEntry.parse(line)
                if entry is None:
                    self._parse_errors += 1
                    if not self.skip_errors:
                        raise ValueError(
                            f"Строка {self._total_lines}: не удалось распарсить"
                        )
                    continue
                yield entry


class LogStats:
    """Агрегирует статистику по набору LogEntry."""

    def __init__(self):
        """Инициализация счётчиков."""
        self.total_requests: int = 0
        self.total_bytes: int = 0
        self.status_codes: Counter = Counter()
        self.methods: Counter = Counter()
        self.ip_requests: Counter = Counter()
        self.path_requests: Counter = Counter()
        self.user_agents: Counter = Counter()
        self.referers: Counter = Counter()
        self.requests_by_hour: Counter = Counter()
        self.errors_4xx: int = 0
        self.errors_5xx: int = 0
        self.unique_ips: set = set()
        self.unique_paths: set = set()
        self._first_ts: Optional[datetime] = None
        self._last_ts: Optional[datetime] = None

    def add(self, entry: LogEntry) -> None:
        """Добавляет одну запись в статистику.

        Args:
            entry: Разобранная запись лога.
        """
        self.total_requests += 1
        self.total_bytes += entry.body_bytes_sent
        self.status_codes[entry.status] += 1
        self.methods[entry.method] += 1
        self.ip_requests[entry.remote_addr] += 1
        self.path_requests[entry.path] += 1
        self.user_agents[entry.http_user_agent] += 1
        self.unique_ips.add(entry.remote_addr)
        self.unique_paths.add(entry.path)

        if entry.http_referer and entry.http_referer != "-":
            self.referers[entry.http_referer] += 1

        if entry.time_local != datetime.min:
            self.requests_by_hour[entry.time_local.strftime("%Y-%m-%d %H:00")] += 1
            if self._first_ts is None or entry.time_local < self._first_ts:
                self._first_ts = entry.time_local
            if self._last_ts is None or entry.time_local > self._last_ts:
                self._last_ts = entry.time_local

        if 400 <= entry.status < 500:
            self.errors_4xx += 1
        elif 500 <= entry.status < 600:
            self.errors_5xx += 1

    def feed(self, parser: NginxLogParser) -> None:
        """Заполняет статистику из парсера.

        Args:
            parser: Экземпляр NginxLogParser.
        """
        for entry in parser.entries():
            self.add(entry)

    def top_n(self, top: int = 10) -> dict:
        """Возвращает топ-N по основным метрикам.

        Args:
            top: Количество элементов в топе.

        Returns:
            Словарь с ключами ip, path, ua, referer.
        """
        return {
            "top_ips": self.ip_requests.most_common(top),
            "top_paths": self.path_requests.most_common(top),
            "top_user_agents": self.user_agents.most_common(top),
            "top_referers": self.referers.most_common(top),
        }

    def summary(self) -> dict:
        """Возвращает сводную статистику в виде словаря."""
        result = {
            "total_requests": self.total_requests,
            "total_bytes_sent": self.total_bytes,
            "unique_ips": len(self.unique_ips),
            "unique_paths": len(self.unique_paths),
            "errors_4xx": self.errors_4xx,
            "errors_5xx": self.errors_5xx,
            "methods": dict(self.methods),
            "status_codes": {str(k): v for k, v in sorted(self.status_codes.items())},
        }
        if self._first_ts and self._last_ts:
            result["time_range"] = {
                "first": self._first_ts.isoformat(),
                "last": self._last_ts.isoformat(),
            }
        return result

    def to_json(self, indent: int = 2) -> str:
        """Сериализует статистику в JSON.

        Args:
            indent: Отступ для форматирования.

        Returns:
            JSON-строка.
        """
        data = self.summary()
        data.update(self.top_n())
        return json.dumps(data, ensure_ascii=False, indent=indent)


def format_human_report(stats: LogStats, top: int) -> str:
    """Формирует человекочитаемый отчёт.

    Args:
        stats: Заполненный экземпляр LogStats.
        top: Размер топа.

    Returns:
        Многострочная строка с отчётом.
    """
    lines = []
    lines.append("=" * 60)
    lines.append("  СТАТИСТИКА NGINX")
    lines.append("=" * 60)
    lines.append(f"  Всего запросов:    {stats.total_requests}")
    lines.append(f"  Уникальных IP:     {len(stats.unique_ips)}")
    lines.append(f"  Уникальных путей:  {len(stats.unique_paths)}")
    lines.append(f"  Отправлено байт:   {stats.total_bytes:,}")
    lines.append(f"  Ошибки 4xx:        {stats.errors_4xx}")
    lines.append(f"  Ошибки 5xx:        {stats.errors_5xx}")

    if stats._first_ts and stats._last_ts:
        lines.append(f"  Период:            {stats._first_ts} — {stats._last_ts}")

    lines.append("\n  Методы запросов:")
    for method, count in stats.methods.most_common():
        lines.append(f"    {method:<8} {count}")

    lines.append("\n  Коды ответов:")
    for code, count in sorted(stats.status_codes.items()):
        lines.append(f"    {code}  {count}")

    top_data = stats.top_n(top)

    lines.append(f"\n  Топ-{top} IP:")
    for ip, count in top_data["top_ips"]:
        lines.append(f"    {ip:<20} {count}")

    lines.append(f"\n  Топ-{top} путей:")
    for path, count in top_data["top_paths"]:
        lines.append(f"    {path:<40} {count}")

    lines.append(f"\n  Топ-{top} User-Agent:")
    for ua, count in top_data["top_user_agents"]:
        lines.append(f"    {ua[:50]:<50} {count}")

    lines.append("=" * 60)
    return "\n".join(lines)


def build_arg_parser() -> argparse.ArgumentParser:
    """Создаёт и настраивает парсер аргументов командной строки.

    Returns:
        Настроенный ArgumentParser.
    """
    parser = argparse.ArgumentParser(
        description="Парсинг и статистика логов nginx.",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog="Пример: python parse_nginx.py /var/log/nginx/access.log --top 5",
    )
    parser.add_argument("logfile", help="Путь к файлу лога nginx")
    parser.add_argument(
        "--top", type=int, default=10, help="Размер топа (по умолчанию: 10)"
    )
    parser.add_argument(
        "--format",
        choices=["text", "json"],
        default="text",
        help="Формат вывода: text или json (по умолчанию: text)",
    )
    parser.add_argument(
        "--output", "-o", type=str, default=None, help="Файл для сохранения отчёта"
    )
    parser.add_argument(
        "--strict",
        action="store_true",
        help="Останавливаться при первой нераспознанной строке",
    )
    return parser


def main() -> int:
    """Точка входа скрипта.

    Returns:
        Код возврата: 0 — успех, 1 — ошибка.
    """
    args = build_arg_parser().parse_args()

    log_path = Path(args.logfile)
    if not log_path.exists():
        print(f"Ошибка: файл не найден: {log_path}", file=sys.stderr)
        return 1

    parser = NginxLogParser(str(log_path), skip_errors=not args.strict)
    stats = LogStats()

    try:
        stats.feed(parser)
    except ValueError as e:
        print(f"Ошибка парсинга: {e}", file=sys.stderr)
        return 1

    if parser.total_lines == 0:
        print("Файл лога пуст.", file=sys.stderr)
        return 1

    if args.format == "json":
        report = stats.to_json()
    else:
        report = format_human_report(stats, args.top)

    if args.output:
        Path(args.output).write_text(report, encoding="utf-8")
        print(f"Отчёт сохранён в {args.output}")
    else:
        print(report)

    if parser.parse_errors > 0:
        print(
            f"Предупреждение: пропущено строк с ошибками: {parser.parse_errors}",
            file=sys.stderr,
        )

    return 0


if __name__ == "__main__":
    sys.exit(main())
```

**Что внутри:**

- **`LogEntry`** — dataclass для одной записи, с методом `parse()` по регулярке combined-формата.
- **`NginxLogParser`** — контекст-менеджер, потоково читает файл, пропускает (или нет) битые строки.
- **`LogStats`** — агрегирует Counter'ы по IP, путям, статусам, методам, UA, referers, часам; считает 4xx/5xx, уникальный IP и пути, временной диапазон.
- **`format_human_report`** — рисует текстовый отчёт.
- **`argparse`** — `--top`, `--format text|json`, `--output`, `--strict`.
- **`main`** — связывает всё вместе, возвращает код возврата.
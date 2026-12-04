## Частые исключения в .NET

| Исключение | Описание |
|---|---|
| `NullReferenceException` | Обращение к члену `null`-ссылки |
| `InvalidCastException` | Неверное приведение типа |
| `IndexOutOfRangeException` | Выход за границы массива/коллекции |
| `ArgumentException` | Неверный аргумент метода |
| `ArgumentNullException` | В метод передан `null` |
| `InvalidOperationException` | Недопустимое состояние объекта |
| `NotSupportedException` | Операция не поддерживается |
| `NotImplementedException` | Член объявлен, но не реализован |
| `KeyNotFoundException` | Ключ не найден в словаре |
| `FileNotFoundException` | Файл не найден |
| `DirectoryNotFoundException` | Каталог не найден |
| `IOException` | Ошибка ввода-вывода |
| `FormatException` | Неверный формат (например, парсинг строки) |
| `OverflowException` | Переполнение арифметического типа |
| `DivideByZeroException` | Деление на ноль |
| `TaskCanceledException` | Отмена асинхронной задачи |
| `ObjectDisposedException` | Обращение к уже удалённому объекту |
| `UnauthorizedAccessException` | Нет прав доступа |
| `TimeoutException` | Истёк таймаут |
| `TaskCanceledException` / `OperationCanceledException` | Операция отменена через `CancellationToken` |

---

## Советы

- **Проверяйте на `null`** — используйте `?.` и `??` для безопасного обращения.
- **Используйте `TryParse`** вместо `Parse` для конвертации строк — avoids `FormatException`.
- **Проверяйте ключи** словарей через `TryGetValue`, а не напрямую по индексу.
- **Используйте `checked`** блок для контроля переполнения.
- **Освобождайте ресурсы** через `using` / `await using` — это снимает проблему `ObjectDisposedException` и утечек.
- **Не глотайте исключения** пустым `catch { }` — это скрывает баги.
- **Ловите конкретные типы**, а не общий `Exception`, если не логируете на верхнем уровне.
- **Используйте `ArgumentNullException.ThrowIfNull()`** (.NET 6+) для guard clauses.
- **Всегда передавайте `CancellationToken`** в асинхронные методы и обрабатывайте `OperationCanceledException`.
- **Проверяйте `IsCancellable`** перед длительными операциями, чтобы корректно реагировать на отмену.
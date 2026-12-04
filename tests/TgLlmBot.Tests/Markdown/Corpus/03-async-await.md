# Async/await в C#

## Суть

`async/await` позволяет писать асинхронный код, который **выглядит** как синхронный, но не блокирует поток во время ожидания.

Ключевая идея: когда вы пишете `await`, метод **возвращает управление** вызывающему коду, пока задача не завершится. Поток при этом освобождается (важно для UI и серверов).

---

## Базовый пример

```csharp
public async Task<string> DownloadDataAsync()
{
    // Поток освобождён, пока ждём
    string result = await httpClient.GetStringAsync("https://example.com");
    return result;
}

// Вызов
string data = await DownloadDataAsync();
```

### Что происходит "под капотом"

Компилятор генерирует **state machine** (структуру), которая:
1. Сохраняет локальные переменные и позицию выполнения
2. При `await` регистрирует continuation (что делать после завершения)
3. Возвращает `Task` вызывающему коду
4. Когда задача завершается — восстанавливает состояние и продолжает выполнение

---

## Вложенные вызовы

```csharp
public async Task ProcessAsync()
{
    // Последовательно — каждый шаг ждёт предыдущий
    var users = await GetUsersAsync();
    var orders = await GetOrdersAsync();
    var reports = await GenerateReportAsync(users, orders);
}

// Это НЕ параллельно! Это последовательное выполнение.
// Общий وقت = время1 + время2 + время3
```

### Параллельное выполнение

```csharp
public async Task ProcessParallelAsync()
{
    // Запускаем оба одновременно
    Task<List<User>> usersTask = GetUsersAsync();
    Task<List<Order>> ordersTask = GetOrdersAsync();

    // Ждём оба
    var users = await usersTask;
    var orders = await ordersTask;

    // Общий время = max(время1, время2)
    var report = await GenerateReportAsync(users, orders);
}

// Или через Task.WhenAll
public async Task ProcessParallelAsync()
{
    var (users, orders) = await Task.WhenAll(
        GetUsersAsync(),
        GetOrdersAsync()
    );
}
```

---

## Вложенные async-вызовы (глубина)

```csharp
public async Task Level1Async()
{
    await Level2Async();
}

public async Task Level2Async()
{
    await Level3Async();
}

public async Task Level3Async()
{
    await Task.Delay(100); // I/O операция
}

// Вызов Level1Async() → Level2 → Level3
// Все не блокируют поток. 
// Стек вызовов НЕ растёт — каждый await "разрывает" стек.
```

---

## Подводные камни

### 1. `.Result` и `.Wait()` — дедлок

```csharp
// ОПАСНО — может привести к дедлоку (особенно в UI/ASP.NET)
string data = DownloadDataAsync().Result;
DownloadDataAsync().Wait();

// ПРАВИЛЬНО
string data = await DownloadDataAsync();
```

**Почему дедлок:** `.Result` блокирует поток и ждёт завершения. Но continuation `await` хочет выполниться на том же контексте (в UI — UI-поток). Получается замкнутый круг.

---

### 2. `async void` —除了 event handlers

```csharp
// ПЛОХО
public async void DoWorkAsync()
{
    await Task.Delay(100);
    throw new Exception("Бум!"); // Это уронит процесс! Никто не поймает.
}

// ХОРОШО
public async Task DoWorkAsync()
{
    await Task.Delay(100);
}
```

`async void` — исключения нельзя перехватить через `try/catch` вызывающего кода.

---

### 3. Забыли `await`

```csharp
public async Task BadAsync()
{
    // Компилятор предупредит (CS4014), но...
    DoWorkAsync(); // Запущено, но не дождёмся!
    // Метод завершится, а DoWorkAsync ещё работает в фоне
}
```

---

### 4. Ложная асинхронность

```csharp
// Бесполезно — блокирует поток, не давая выигрыша
public async Task<int> BadAsync()
{
    int result = await Task.Run(() => HeavyComputation());
    return result;
}

// Если computation — CPU-bound, лучше:
public Task<int> GoodAsync()
{
    return Task.Run(() => HeavyComputation());
}
```

`async/await` полезен для **I/O-bound** операций (сеть, диск, БД). Для CPU-bound — используйте `Task.Run`, но сам метод не делайте `async` без нужды.

---

### 5. CancellationToken — легко забыть

```csharp
public async Task<string> FetchAsync(CancellationToken ct)
{
    // Без токена отмена невозможна
    var response = await httpClient.GetAsync(url, ct);
    return await response.Content.ReadAsStringAsync(ct);
}
```

---

### 6. ConfigureAwait(false) в библиотеках

```csharp
// В библиотечном коде — не захватывайте контекст:
var data = await httpClient.GetStringAsync(url)
    .ConfigureAwait(false);
```

Иначе код продолжится на исходном `SynchronizationContext` (UI-поток), что может вызвать дедлоки у потребителя.

---

## Шпаргалка

| Ситуация | Решение |
|----------|---------|
| Последовательные I/O | Просто `await` подряд |
| Параллельные I/O | `Task.WhenAll` |
| CPU-bound | `Task.Run`, без лишнего `async` |
| Библиотека | `ConfigureAwait(false)` |
| Отмена | `CancellationToken` везде |
| Никогда | `.Result`, `.Wait()`, `async void` |
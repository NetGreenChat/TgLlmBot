# HTTP-сервер на ASP.NET Core Minimal API

## Program.cs

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

// ============================================================
// 1. СОЗДАНИЕ БИЛДАРА ПРИЛОЖЕНИЯ
// ============================================================
// WebApplication — это точка входа ASP.NET Core приложения.
// Builder настраивает сервисы (DI-контейнер), а Build() создаёт приложение.
var builder = WebApplication.CreateBuilder(args);

// ============================================================
// 2. РЕГИСТРАЦИЯ СЕРВИСОВ В DI-КОНТЕЙНЕРЕ
// ============================================================
// Все сервисы регистрируются ДО вызова app.Build()
// или до app.Run() — порядок имеет значение.

// Регистрируем singleton-хранилище данных
builder.Services.AddSingleton<ItemStore>();

// Можно добавить CORS, если сервер будет доступен с других доменов
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

// ============================================================
// 3. ПОСТРОЕНИЕ ПРИЛОЖЕНИЯ
// ============================================================
// После регистрации сервисов создаём экземпляр приложения
var app = builder.Build();

// ============================================================
// 4. НАСТРОЙКА MIDDLEWARE-КОНВЕЙЕРА
// ============================================================
// Middleware выполняется по порядку. Каждый компонент может
// обработать запрос или передать его дальше через next().

app.UseCors(); // активируем CORS

// Кастомный middleware для логирования запросов
app.Use(async (context, next) =>
{
    var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
    logger.LogInformation("→ {Method} {Path}", context.Request.Method, context.Request.Path);

    await next(); // передаём управление следующему middleware

    logger.LogInformation("← {StatusCode}", context.Response.StatusCode);
});

// ============================================================
// 5. ОПРЕДЕЛЕНИЕ МАРШРУТОВ (Minimal API endpoints)
// ============================================================

// --- GET: получить все элементы ---
app.MapGet("/api/items", (ItemStore store) =>
{
    // ItemStore инжектится автоматически через DI
    return Results.Ok(store.GetAll());
});

// --- GET: получить элемент по ID ---
app.MapGet("/api/items/{id:int}", (int id, ItemStore store) =>
{
    // {id:int} — constraint: маршрут сматчится только если id — число
    var item = store.GetById(id);

    // Results.NotFound() вернёт 404, Results.Ok() — 200
    return item is not null
        ? Results.Ok(item)
        : Results.NotFound(new { message = $"Item {id} not found" });
});

// --- POST: создать новый элемент ---
app.MapPost("/api/items", async (HttpContext context, ItemStore store) =>
{
    // Читаем тело запроса как JSON
    var newItem = await context.Request.ReadFromJsonAsync<CreateItemRequest>();

    // Валидация вручную
    if (newItem is null || string.IsNullOrWhiteSpace(newItem.Name))
    {
        return Results.BadRequest(new { message = "Name is required" });
    }

    var created = store.Add(newItem.Name, newItem.Description);

    // 201 Created + заголовок Location + тело ответа
    return Results.Created($"/api/items/{created.Id}", created);
});

// --- PUT: обновить элемент ---
app.MapPut("/api/items/{id:int}", async (int id, HttpContext context, ItemStore store) =>
{
    var updated = await context.Request.ReadFromJsonAsync<CreateItemRequest>();
    if (updated is null)
        return Results.BadRequest();

    var result = store.Update(id, updated.Name, updated.Description);
    return result ? Results.NoContent() : Results.NotFound();
});

// --- DELETE: удалить элемент ---
app.MapDelete("/api/items/{id:int}", (int id, ItemStore store) =>
{
    return store.Delete(id)
        ? Results.NoContent()
        : Results.NotFound();
});

// --- Grouping: маршруты с общим префиксом и middleware ---
var api = app.MapGroup("/api/v2")
             .WithTags("V2 API");

api.MapGet("/status", () => Results.Ok(new
{
    status = "running",
    time = DateTime.UtcNow,
    version = "2.0"
}));

// ============================================================
// 6. ЗАПУСК СЕРВЕРА
// ============================================================
// app.Run() — блокирует поток и запускает Kestrel (встроенный сервер)
app.Run();


// ============================================================
// МОДЕЛИ ДАННЫХ (записи — immutable, компактнее классов)
// ============================================================

// Ответ
record Item(int Id, string Name, string? Description, DateTime CreatedAt);

// Запрос на создание/обновление
record CreateItemRequest(string Name, string? Description);


// ============================================================
// in-memory хранилище (singleton)
// ============================================================
class ItemStore
{
    private int _nextId = 1;
    private readonly Dictionary<int, Item> _items = new();
    private readonly Lock _lock = new(); // потокобезопасность

    public List<Item> GetAll()
    {
        lock (_lock)
            return _items.Values.ToList();
    }

    public Item? GetById(int id)
    {
        lock (_lock)
            return _items.GetValueOrDefault(id);
    }

    public Item Add(string name, string? description)
    {
        lock (_lock)
        {
            var item = new Item(_nextId++, name, description, DateTime.UtcNow);
            _items[item.Id] = item;
            return item;
        }
    }

    public bool Update(int id, string name, string? description)
    {
        lock (_lock)
        {
            if (!_items.TryGetValue(id, out var existing))
                return false;

            _items[id] = existing with { Name = name, Description = description };
            return true;
        }
    }

    public bool Delete(int id)
    {
        lock (_lock)
            return _items.Remove(id);
    }
}
```

## Ключевые моменты

| Концепция | Суть |
|-----------|------|
| **Minimal API** | Маршруты описываются lambda-делегатами без контроллеров — меньше бойлерплейта |
| **DI через параметры** | `ItemStore store` в параметрах handler'а — ASP.NET Core автоматически резолвит из контейнера |
| **Results.\*** | Статические фабричные методы (`Ok`, `Created`, `NotFound`, `BadRequest`) — явный контроль над HTTP-статусом |
| **Route constraints** | `{id:int}` — маршрутизация учитывает тип параметра, `404` вместо `400` при нечисловом id |
| **Middleware pipeline** | `app.Use(...)` — конвейер, каждый middleware вызывает `next()` для продолжения |
| **MapGroup** | Группирует маршруты с общим префиксом, тегами, middleware — удобно для версионирования |
| **record** | Компактный immutable-тип с value-семантикой — идеален для DTO |
| **Thread safety** | `lock` в `ItemStore` — потому что singletonshared между потоками Kestrel |

## Запуск

```bash
dotnet new web -n MyApi
cd MyApi
# заменить Program.cs на код выше
dotnet run
```

Сервер поднимется на `http://localhost:5000` (или `https://localhost:7xxx`). Тестирование:

```bash
curl http://localhost:5000/api/items
curl -X POST http://localhost:5000/api/items \
  -H "Content-Type: application/json" \
  -d '{"name":"Test","description":"hello"}'
```
# Generics в TypeScript

Дженерики — это способ создавать **компоненты, работающие с разными типами**, сохраняя при этом типобезопасность. Представь их как **параметры для типов**, аналогично параметрам для функций.

---

## `Array<T>`

`T` — это **type parameter**. `Array<T>` —generic-тип, который говорит: "массив, элементы которого имеют тип `T`".

```typescript
// Без дженериков — тип неясен
const nums = [1, 2, 3];          // TypeScript выведет number[]
const names = ["Alice", "Bob"]; // string[]

// Явное указание
const ids: Array<number> = [1, 2, 3];
const words: Array<string> = ["hello", "world"];

// Ошибка: нельзя поместить строку в массив чисел
ids.push("four"); // ❌ Type 'string' is not assignable to type 'number'
```

Без дженериков TypeScript выводил бы `any[]`, и мы потеряли бы проверку типов.

---

## `Record<K, V>`

Создаёт объект, где **ключи имеют тип `K`**, а **значения — тип `V`**.

```typescript
// Record принимает два параметра: тип ключей и тип значений
type UserRole = "admin" | "editor" | "viewer";

const permissions: Record<UserRole, string[]> = {
  admin:  ["read", "write", "delete"],
  editor: ["read", "write"],
  viewer: ["read"],
};

// Ошибка: "guest" не входит в UserRole
permissions.guest = []; // ❌ Property 'guest' does not exist

// Ошибка: значение должно быть string[], а не number
permissions.admin = 42; // ❌ Type 'number' is not assignable to type 'string[]'
```

TypeScript гарантирует, что **все ключи из `K` присутствуют** в объекте.

---

## `Partial<T>`

Встроенная utility-типизация. Берёт тип `T` и делает **все поля опциональными**.

```typescript
interface User {
  name: string;
  age: number;
  email: string;
}

// Partial делает все поля необязательными
function updateProfile(user: Partial<User>): void {
  if (user.name) {
    console.log(`Имя: ${user.name}`);
  }
  // Можно передать объект с любым подмножеством полей
}

updateProfile({ name: "Alice" });           // ✅
updateProfile({ age: 30, email: "a@b.c" }); // ✅
updateProfile({});                           // ✅
```

Типичный кейс — **функции обновления**, где передаётся только то, что нужно изменить.

---

## Свой generic-тип

```typescript
// Функция, которая возвращает пару [значение, ключ]
function findKey<T>(obj: Record<string, T>, target: T): string | undefined {
  for (const key in obj) {
    if (obj[key] === target) return key;
  }
  return undefined;
}

const scores = { alice: 100, bob: 85, carol: 92 };
findKey(scores, 85); // → "bob", тип аргумента выведется как string
```

Здесь `T` выводится автоматически из контекста вызова — `number` в данном случае.

---

**Итого**: дженерики позволяют писать код **один раз**, но использовать его с **любыми типами** без потери проверки. `Array<T>` — массивы, `Record<K, V>` — словари, `Partial<T>` — частичные типы.
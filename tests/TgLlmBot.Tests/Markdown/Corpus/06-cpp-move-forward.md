# std::move и std::forward

## Ключевая идея

Оба ничего не "перемещают" буквально — они лишь **превращают lvalue в rvalue reference**, чтобы разрешить перегрузки, принимающие `T&&`. Реальное перемещение делает конструктор/оператор присваивания перемещения.

---

## std::move

Просто каст: `static_cast<T&&>(x)`. После вызова `x` формально остаётся в "валидном, но незаполненном" состоянии.

```cpp
std::vector<int> a = {1, 2, 3};
std::vector<int> b = std::move(a);
// b теперь {1, 2, 3} — буфер перемещён, а не скопирован
// a — пустой (или валидный, но неопределённый)
```

### С std::unique_ptr

`unique_ptr` **нельзя копировать**, только перемещать — `std::move` здесь не опция, а необходимость:

```cpp
auto p1 = std::make_unique<int>(42);

// std::unique_ptr<int> p2 = p1;       // ошибка компиляции!
std::unique_ptr<int> p2 = std::move(p1); // OK: владение передано
// p1 == nullptr
```

### С vector::push_back

```cpp
std::vector<std::unique_ptr<int>> vec;
auto p = std::make_unique<int>(7);

vec.push_back(std::move(p)); // OK: unique_ptr перемещён внутрь вектора
// p == nullptr

// vec.push_back(p);         // ошибка: нельзя скопировать unique_ptr
```

---

## std::forward

Используется в **шаблонных** функциях для *идеальной передачи* — сохраняет категорию значения (lvalue или rvalue) исходного выражения:

```cpp
template<typename T>
void wrapper(T&& arg) {           // форвардирующий ссылка
    // std::move(arg)  — всегда rvalue, теряем информацию
    // std::forward<T>(arg) — rvalue, если T выведена как U&&,
    //                        lvalue, если T выведена как U&
    process(std::forward<T>(arg));
}
```

### Практический пример с push_back

```cpp
template<typename Container, typename T>
void add(Container& c, T&& val) {
    c.push_back(std::forward<T>(val));
}

std::vector<std::unique_ptr<int>> vec;
auto p = std::make_unique<int>(99);

add(vec, std::move(p));  // T = unique_ptr → forward → rvalue → перемещение
add(vec, p);             // T = unique_ptr& → forward → lvalue → ошибка (не скопируешь)
```

Если бы внутри стоял `std::move(val)`, то `add(vec, p)` с lvalue тоже пытался бы переместить — **непредсказуемое поведение** для типов, которые можно и скопировать, и переместить.

---

## Шпаргалка

| | Когда использовать |
|---|---|
| `std::move(x)` | Конкретный тип, ты **сознательно** хочешь переместить |
| `std::forward<T>(x)` | Шаблонный код, нужно **сохранить** категорию аргумента |
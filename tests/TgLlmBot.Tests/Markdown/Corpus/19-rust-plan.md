# План изучения Rust за 12 недель

---

## Неделя 1: Знакомство с языком и окружение

- **Установка и настройка**
  - Установка Rust через [rustup](https://rustup.rs/)
  - Настройка редактора: [VS Code + rust-analyzer](https://rust-analyzer.github.io/) или [IntelliJ Rust](https://www.jetbrains.com/rust/)
  - Изучение `cargo`: `new`, `build`, `run`, `check`
  - Настройка форматтера `rustfmt` и линтера `clippy`
- **Основы синтаксиса**
  - Переменные, mutability, тенирование
  - Базовые типы данных (i32, f64, bool, char)
  - Функции и выражения
  - Условные операторы `if/else`, циклы `loop`, `while`, `for`
- **Практика**
  - Прочитать главы 1–3 книги [The Rust Programming Language](https://doc.rust-lang.org/book/)
  - Решить первые задачи на [Exercism Rust track](https://exercism.org/tracks/rust)

---

## Неделя 2: Владение и заимствование

- **Концепция ownership**
  - Правила владения (ownership rules)
  - Перемещение значений (move semantics)
  - Копирование (Copy trait)
- **Заимствование и ссылки**
  - Неизменяемые ссылки `&T`
  - Изменяемые ссылки `&mut T`
  - Правила заимствования (borrowing rules)
  - Время жизни ссылок (lifetimes) — базовое понятие
- **Практика**
  - Прочитать главу 4 книги [The Rust Book](https://doc.rust-lang.org/book/ch04-00-understanding-ownership.html)
  - Посмотреть видео [Ownership от Jon Gjengset](https://www.youtube.com/watch?list=PLqbS7AVVErFiWJOAF_4ppKdxLaMsUijbc)
  - Поиграть с визуализацией: [Rust by Example — Ownership](https://doc.rust-lang.org/rust-by-example/types.html)

---

## Неделя 3: Структуры и перечисления

- **Structs**
  - Определённые структуры (named field structs)
  - Кортежные структуры (tuple structs)
  - Структуры-единицы (unit structs)
  - Методы: `impl`, `self`, `&self`, `&mut self`
  - Ассоциативные функции (похожие на статические методы)
- **Enums и паттерны**
  - Перечисления с данными
  - `Option<T>` и работа с ним
  - `match` и exhaustive matching
  - if let, while let конструкции
- **Практика**
  - Прочитать главы 5–6 книги [The Rust Book](https://doc.rust-lang.org/book/)
  - Реализовать мини-проект: консольную игру «Угадай число»
  - Пройти уроки на [Rust by Example](https://doc.rust-lang.org/rust-by-example/)

---

## Неделя 4: Модульная система и проекты

- **Модули**
  - `mod`, `pub`, `use`
  - Пути: абсолютные и относительные
  - `super`, `self`, `crate`
  - Внешние крейты и `Cargo.toml`
- **Организация проекта**
  - Структура `src/lib.rs` и `src/main.rs`
  - Разделение на подмодули
  - Реэкспорт и публичный API
- **Практика**
  - Прочитать главу 7 книги [The Rust Book](https://doc.rust-lang.org/book/ch07-00-managing-growing-projects-with-packages-crates-and-modules.html)
  - Создать библиотеку с несколькими модулями (например, утилиты для работы со строками)
  - Опубликовать на [crates.io](https://crates.io/) (можно как unpublished)

---

## Неделя 5: Коллекции и дженерики

- **Коллекции**
  - `Vec<T>` — динамические массивы
  - `String` vs `&str`
  - `HashMap<K, V>`
  - `HashSet<T>`
  - Iterator protocol: `iter()`, `into_iter()`, `iter_mut()`
- **Дженерики**
  - Дженерики в функциях, структурах, enum
  - Ограничения (trait bounds)
  - Производственные ограничения (`where` clauses)
- **Практика**
  - Прочитать главы 8–9 книги [The Rust Book](https://doc.rust-lang.org/book/)
  - Реализовать свой `Vector` с базовыми операциями
  - Написать функцию на дженериках для поиска максимального элемента

---

## Неделя 6: Трейты и полиморфизм

- **Основы трейтов**
  - Объявление и реализация трейтов
  - Трейты как параметры (impl Trait)
  - Значения по умолчанию
- **Распространённые трейты**
  - `Debug`, `Clone`, `Copy`
  - `PartialEq`, `Eq`, `Ord`
  - `From`, `Into`, `TryFrom`, `TryInto`
  - `Display`, `Drop`
- **Практика**
  - Прочитать главу 10 книги [The Rust Book](https://doc.rust-lang.org/book/ch10-02-traits.html)
  - Реализовать трейты для своих типов
  - Изучить [Rust Design Patterns — Trait Pattern](https://rust-unofficial.github.io/patterns/patterns/behavioural/typestate.html)

---

## Неделя 7: Обработка ошибок

- **Механизмы ошибок**
  - `panic!` и когда он уместен
  - `Result<T, E>` и комбинаторы (`map`, `and_then`, `unwrap_or`)
  - Оператор `?`
- **Кастомные ошибки**
  - Реализация трейта `std::error::Error`
  - Библиотека [thiserror](https://docs.rs/thiserror/) для библиотек
  - Библиотека [anyhow](https://docs.rs/anyhow/) для приложений
- **Практика**
  - Прочитать главу 9 книги [The Rust Book](https://doc.rust-lang.org/book/ch09-00-error-handling.html)
  - Переписать предыдущие проекты с proper error handling
  - Изучить [Guide to error handling in Rust](https://doc.rust-lang.org/book/ch09-02-recoverable-errors-with-result.html)

---

## Неделя 8: Умные указатели

- **Box, Rc, Arc**
  - `Box<T>` — выделение в куче
  - `Rc<T>` — single-thread reference counting
  - `Arc<T>` — atomically reference counting
  - `Weak<T>` — разрыв циклов ссылок
- **Interior mutability**
  - `Cell<T>` и `RefCell<T>`
  - `Rc<RefCell<T>>` паттерн
  - Правила заимствования во время выполнения
- **Практика**
  - Прочитать главу 15 книги [The Rust Book](https://doc.rust-lang.org/book/ch15-00-smart-pointers.html)
  - Реализовать простой односвязный список через `Rc`/`Box`
  - Изучить [Smart Pointers в Rust by Example](https://doc.rust-lang.org/rust-by-example/std/box.html)

---

## Неделя 9: Многопоточность и конкурентность

- **Потоки**
  - `std::thread::spawn`
  - Каналы: `mpsc`, `sync`
  - `Arc<Mutex<T>>` и `Arc<RwLock<T>>`
- **Асинхронное программирование**
  - Концепция `async`/`await`
  - Исполнители: [tokio](https://tokio.rs/), [async-std](https://async.rs/)
  - `Future`, `Pin`
- **Практика**
  - Прочитать главу 16 книги [The Rust Book](https://doc.rust-lang.org/book/ch16-00-shared-state-concurrency.html)
  - Написать многопоточный генератор чисел Фибоначчи
  - Создать простой async HTTP-клиент с помощью `tokio` и [reqwest](https://docs.rs/reqwest/)

---

## Неделя 10: Экосистема и инструменты

- **Cargo и зависимости**
  - Workspaces
  - Фичи (features)
  - Профили сборки (dev, release)
  - Кросс-компиляция
- **Тестирование**
  - Юнит-тесты (`#[test]`)
  - Интеграционные тесты в `tests/`
  - Документационные тесты
  - Библиотека [rstest](https://docs.rs/rstest/) для параметризации
- **Инструменты**
  - `cargo doc`, `cargo clippy`, `cargo audit`
  - [cargo-expand](https://github.com/dtolnay/cargo-expand)
  - CI/CD с GitHub Actions
- **Практика**
  - Прочитать главу 11 книги [The Rust Book](https://doc.rust-lang.org/book/ch11-00-testing-rust.html)
  - Написать тесты для библиотеки из недели 4
  - Настроить GitHub Actions для CI

---

## Неделя 11: Практический проект — CLI или веб

- **Вариант A: CLI-утилита**
  - Библиотека [clap](https://docs.rs/clap/) для аргументов
  - Библиотека [serde](https://serde.rs/) для сериализации
  - Чтение/запись файлов, обработка ошибок
  - Публикация на crates.io
- **Вариант B: Веб-приложение**
  - Фреймворк [Actix Web](https://actix.rs/) или [Axum](https://github.com/tokio-rs/axum)
  - Роутинг, middleware, JSON
  - Работа с базой данных через [SQLx](https://github.com/launchbadge/sqlx) или [Diesel](https://diesel.rs/)
  - Деплой (Docker + Fly.io / Railway)
- **Практика**
  - Выбрать один из вариантов и реализовать полноценный проект
  - Пократь тестами (coverage > 70%)
  - Написать README и документацию

---

## Неделя 12: Углублённое изучение и continued learning

- **Продвинутые темы**
  - Lifetimes в сложных сигнатурах
  - unsafe Rust — базовые операции и правила
  - Макросы: декларативные (`macro_rules!`) и процедурные
  - FFI — взаимодействие с C
- **Источники для дальнейшего роста**
  - Книга [Rust for Rustaceans](https://rust-for-rustaceans.com/) (Jon Gjengset)
  - [Rust Async Book](https://rust-lang.github.io/async-book/)
  - YouTube-канал [Jon Gjengset](https://www.youtube.com/@jonhoo) и [No Boilerplate](https://www.youtube.com/@NoBoilerplate)
  - Рассылка [This Week in Rust](https://this-week-in-rust.org/)
- **Практика**
  - contribute в open-source проекты на Rust (начать с labels `good first issue`)
  - Решать задачи на [Advent of Code](https://adventofcode.com/) или [Codewars](https://www.codewars.com/)
  - Написать техническую статью или blog post по изученному
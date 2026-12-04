# HTML-страница с формой регистрации

```html
<!DOCTYPE html>
<html lang="ru">
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <title>Регистрация</title>
    <style>
        body {
            font-family: Arial, sans-serif;
            max-width: 400px;
            margin: 50px auto;
            padding: 20px;
            background: #f4f4f4;
        }
        form {
            background: #fff;
            padding: 30px;
            border-radius: 8px;
            box-shadow: 0 2px 5px rgba(0,0,0,0.1);
        }
        h2 {
            text-align: center;
            margin-bottom: 20px;
        }
        label {
            display: block;
            margin-bottom: 5px;
            font-weight: bold;
        }
        input {
            width: 100%;
            padding: 10px;
            margin-bottom: 15px;
            border: 1px solid #ccc;
            border-radius: 4px;
            box-sizing: border-box;
        }
        button {
            width: 100%;
            padding: 12px;
            background: #007bff;
            color: white;
            border: none;
            border-radius: 4px;
            cursor: pointer;
            font-size: 16px;
        }
        button:hover {
            background: #0056b3;
        }
    </style>
</head>
<body>
    <form action="/register" method="POST">
        <h2>Регистрация</h2>

        <label for="username">Имя пользователя</label>
        <input type="text" id="username" name="username" placeholder="Введите имя" required minlength="3">

        <label for="email">Email</label>
        <input type="email" id="email" name="email" placeholder="you@example.com" required>

        <label for="password">Пароль</label>
        <input type="password" id="password" name="password" placeholder="Минимум 8 символов" required minlength="8">

        <label for="confirm">Подтверждение пароля</label>
        <input type="password" id="confirm" name="confirm_password" placeholder="Повторите пароль" required>

        <button type="submit">Зарегистрироваться</button>
    </form>
</body>
</html>
```

---

## Объяснение тегов и атрибутов

### Тег `<form>`

Контейнер, объединяющий все элементы формы. Основные атрибуты:

- **`action`** — URL, на который отправятся данные после отправки формы (`/register`)
- **`method`** — HTTP-метод отправки: `GET` (данные в URL) или `POST` (данные в теле запроса, используется для чувствительных данных)

### Тег `<input>`

Создаёт поле ввода. Один из самых универсальных тегов в HTML. Ключевые атрибуты:

- **`type`** — определяет тип поля: `text`, `email`, `password` и др. Браузер может добавлять свою валидацию (например, проверка формата email)
- **`name`** — имя поля, под которым данные придут на сервер. Без него поле не отправляется
- **`id`** — уникальный идентификатор, нужен для связи с `<label>`
- **`placeholder`** — подсказка внутри поля, исчезает при вводе
- **`required`** — поле обязательно для заполнения (браузер не даст отправить форму пустой)
- **`minlength`** — минимальная длина вводимого текста

### Тег `<label>`

Текстовая метка для поля ввода. Атрибут:

- **`for`** — указывает на `id` связанного поля. Когда пользователь кликает на метку, фокус переходит на соответствующий `input`. Это улучшает доступность (accessibility) — скринридеры correctly озвучивают, к какому полю относится подпись.

### Связка label + input

```html
<label for="email">Email</label>
<input type="email" id="email" ...>
```

Значение `for="email"` связывается с `id="email"` — это не обязательное требование для работы, но хорошая практика для доступности и удобства.
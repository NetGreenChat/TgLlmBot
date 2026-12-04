# Интеграл ∫ x² sin(x) dx по частям

## Формула интегрирования по частям

$$\int u \, dv = uv - \int v \, du$$

---

## Шаг 1: Первый вызов формулы

Выбираем:

| | |
|---|---|
| $u = x^2$ | $dv = \sin(x)\,dx$ |
| $du = 2x\,dx$ | $v = -\cos(x)$ |

Подставляем в формулу:

$$\int x^2 \sin(x)\,dx = -x^2 \cos(x) - \int (-\cos(x)) \cdot 2x\,dx$$

$$\boxed{= -x^2 \cos(x) + 2\int x \cos(x)\,dx}$$

---

## Шаг 2: Второй вызов формулы

Осталось вычислить $\int x \cos(x)\,dx$. Снова по частям:

| | |
|---|---|
| $u = x$ | $dv = \cos(x)\,dx$ |
| $du = dx$ | $v = \sin(x)$ |

Подставляем:

$$\int x \cos(x)\,dx = x \sin(x) - \int \sin(x)\,dx$$

$$= x \sin(x) - (-\cos(x))$$

$$= x \sin(x) + \cos(x)$$

---

## Шаг 3: Собираем ответ

Подставляем результат Шага 2 в выражение из Шага 1:

$$\int x^2 \sin(x)\,dx = -x^2 \cos(x) + 2\bigl(x \sin(x) + \cos(x)\bigr) + C$$

---

## Итоговый ответ

$$\boxed{\int x^2 \sin(x)\,dx = -x^2 \cos(x) + 2x \sin(x) + 2\cos(x) + C}$$

---

## Проверка (дифференцированием)

$$\frac{d}{dx}\Big[-x^2\cos x + 2x\sin x + 2\cos x\Big]$$

| Слагаемое | Производная |
|---|---|
| $-x^2 \cos x$ | $-2x\cos x + x^2 \sin x$ |
| $+2x \sin x$ | $2\sin x + 2x\cos x$ |
| $+2\cos x$ | $-2\sin x$ |

Складываем:

$$x^2\sin x \underbrace{- 2x\cos x + 2x\cos x}_{0} + \underbrace{2\sin x - 2\sin x}_{0} = x^2 \sin x \quad \checkmark$$
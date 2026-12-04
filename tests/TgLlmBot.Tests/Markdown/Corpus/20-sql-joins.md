# SQL JOIN-ы

## Исходные таблицы

**employees**

| id | name   | dept_id |
|----|--------|---------|
| 1  | Alice  | 10      |
| 2  | Bob    | 20      |
| 3  | Carol  | 30      |
| 4  | Dave   | NULL    |

**departments**

| id | dept_name |
|----|-----------|
| 10 | Engineering |
| 20 | Marketing |
| 30 | Sales     |
| 40 | HR        |

---

## 1. INNER JOIN

Только совпадающие строки из **обеих** таблиц.

```sql
SELECT e.name, d.dept_name
FROM employees e
INNER JOIN departments d ON e.dept_id = d.id;
```

| name  | dept_name   |
|-------|-------------|
| Alice | Engineering |
| Bob   | Marketing   |
| Carol | Sales       |

Dave отсёкся — у него `dept_id = NULL`, совпадения нет. HR отсёлся — нет сотрудника.

---

## 2. LEFT JOIN

**Все** строки из левой таблицы + совпадения из правой (или `NULL`).

```sql
SELECT e.name, d.dept_name
FROM employees e
LEFT JOIN departments d ON e.dept_id = d.id;
```

| name  | dept_name   |
|-------|-------------|
| Alice | Engineering |
| Bob   | Marketing   |
| Carol | Sales       |
| Dave  | NULL        |

---

## 3. RIGHT JOIN

**Все** строки из правой таблицы + совпадения из левой (или `NULL`).

```sql
SELECT e.name, d.dept_name
FROM employees e
RIGHT JOIN departments d ON e.dept_id = d.id;
```

| name  | dept_name   |
|-------|-------------|
| Alice | Engineering |
| Bob   | Marketing   |
| Carol | Sales       |
| NULL  | HR          |

---

## 4. FULL JOIN

Всё из **обеих** таблиц. Не совпало — `NULL` с обеих сторон.

```sql
SELECT e.name, d.dept_name
FROM employees e
FULL JOIN departments d ON e.dept_id = d.id;
```

| name  | dept_name   |
|-------|-------------|
| Alice | Engineering |
| Bob   | Marketing   |
| Carol | Sales       |
| Dave  | NULL        |
| NULL  | HR          |

---

## 5. CROSS JOIN

**Декартово произведение** — каждая строка левой × каждая строка правой. Без условия `ON`.

```sql
SELECT e.name, d.dept_name
FROM employees e
CROSS JOIN departments d;
```

| name  | dept_name   |
|-------|-------------|
| Alice | Engineering |
| Alice | Marketing   |
| Alice | Sales       |
| Alice | HR          |
| Bob   | Engineering |
| Bob   | Marketing   |
| ...   | ...         |

4 × 4 = **16 строк**.

---

## Шпаргалка

| JOIN        | Левая таблица | Правая таблица |
|-------------|:---:|:---:|
| INNER       | только совпадения ||
| LEFT        | все  | совпадения или NULL |
| RIGHT       | совпадения или NULL | все |
| FULL        | все  | все |
| CROSS       | декартово произведение ||
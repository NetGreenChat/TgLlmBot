# Nested Markdown: Blockquote with Code & Table, Plus an Alert

Below is an example that places a short explanation, a fenced Python code block (with an intentional blank line inside), and a small table — all nested within a single blockquote. After that, a GitHub-style `[!WARNING]` alert provides a tip.

---

## Rendered Example

> ### Understanding Fibonacci
>
> The Fibonacci sequence is a series where each number is the sum of the two preceding ones, starting from 0 and 1.
>
> ```python
> def fibonacci(n):
>     if n <= 1:
>         return n
>
>     return fibonacci(n - 1) + fibonacci(n - 2)
> ```
>
> | Index | Value |
> |-------|-------|
> | 0     | 0     |
> | 1     | 1     |
> | 2     | 1     |
> | 3     | 2     |
> | 4     | 3     |
> | 5     | 5     |

> [!WARNING]
> **Tip:** For large values of `n`, this recursive implementation becomes extremely slow (O(2ⁿ) time complexity). Consider using an iterative approach or memoization with `@functools.lru_cache` for better performance.

---

## Raw Markdown Source

````markdown
> ### Understanding Fibonacci
>
> The Fibonacci sequence is a series where each number is the sum of the two preceding ones, starting from 0 and 1.
>
> ```python
> def fibonacci(n):
>     if n <= 1:
>         return n
>
>     return fibonacci(n - 1) + fibonacci(n - 2)
> ```
>
> | Index | Value |
> |-------|-------|
> | 0     | 0     |
> | 1     | 1     |
> | 2     | 1     |
> | 3     | 2     |
> | 4     | 3     |
> | 5     | 5     |

> [!WARNING]
> **Tip:** For large values of `n`, this recursive implementation becomes extremely slow (O(2ⁿ) time complexity). Consider using an iterative approach or memoization with `@functools.lru_cache` for better performance.
````

---

## Key Points

| Element | How It Works |
|---------|-------------|
| **Blockquote nesting** | Every line inside the quote is prefixed with `>` |
| **Fenced code in blockquote** | The triple backticks are also prefixed with `>` so they stay inside the quote |
| **Empty line in code block** | A line with just `>` preserves the blank line inside the fenced block |
| **Table in blockquote** | Pipe characters follow the `>` prefix just like normal content |
| **Alert block** | The `> [!WARNING]` syntax is a GitHub-flavored Markdown extension that renders a styled callout |
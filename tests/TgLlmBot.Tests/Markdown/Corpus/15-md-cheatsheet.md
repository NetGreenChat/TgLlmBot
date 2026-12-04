# 📝 The Ultimate Markdown Cheat Sheet

---

## 1. Headings

# Heading Level 1
## Heading Level 2
### Heading Level 3
#### Heading Level 4
##### Heading Level 5
###### Heading Level 6

---

## 2. Text Formatting

| Feature | Syntax | Renders As |
|---|---|---|
| **Bold** | `**bold**` or `__bold__` | **bold** |
| *Italic* | `*italic*` or `_italic_` | *italic* |
| ***Bold + Italic*** | `***both***` | ***both*** |
| ~~Strikethrough~~ | `~~strikethrough~~` | ~~strikethrough~~ |
| `<u>Underline</u>` | `<u>underline</u>` | <u>underline</u> |
| ==Highlight== | `==highlight==` *(GFM)* | ==highlight== |
| **Bold with *italic*** | `**bold with *italic***` | **bold with *italic*** |

---

## 3. Lists

### 3a. Unordered List

- 🍎 Apples
- 🍌 Bananas
- 🍒 Cherries

### 3b. Ordered List

1. First item
2. Second item
3. Third item

### 3c. Mixed & Nested List

1. **Fruits**
   - Tropical
     - 🥭 Mango
     - 🍍 Pineapple
   - Berries
     - 🫐 Blueberries
     - 🍓 Strawberries
2. **Vegetables**
   - Leafy greens
     - 🥬 Lettuce
     - 🥦 Broccoli
3. **Grains**
   - 🌾 Wheat
   - 🌾 Rice

### 3d. Task List

- [x] Learn basic Markdown syntax
- [x] Create a cheat sheet
- [ ] Master advanced formatting
- [ ] Share with the world 🚀

---

## 4. Tables

| Left-Aligned | Center-Aligned | Right-Aligned |
|:------------|:--------------:|-------------:|
| `:---` | `:---:` | `---:` |
| Apple | 🍎 Fruit | 100 |
| Carrot | 🥕 Vegetable | 50 |
| Bread | 🍞 Grain | 200 |

> **Tip:** Use `|` for columns and `-` for the header separator. Colons (`:`) control alignment.

---

## 5. Code

### 5a. Inline Code

Use `printf("Hello, World!");` to print text. The variable `x = 42` is an integer.

### 5b. Fenced Code Block

```python
def greet(name: str) -> str:
    """Return a greeting message."""
    return f"Hello, {name}! Welcome to Markdown."

print(greet("World"))
```

```javascript
const fibonacci = (n) => {
    if (n <= 1) return n;
    return fibonacci(n - 1) + fibonacci(n - 2);
};

console.log(fibonacci(10)); // 55
```

---

## 6. Blockquotes

> This is a top-level blockquote.
>
> It can span multiple lines and paragraphs.

> A nested blockquote:
>
> > This is nested one level deep.
> >
> > > And this is nested two levels deep!
> > >
> > > Back to level one.
>
> Back to top level.

> **A callout-style blockquote:**
>
> 💡 **Pro tip:** You can combine blockquotes with **bold**, *italic*, `code`, and other formatting!

---

## 7. Links

- [GitHub](https://github.com) — the largest code hosting platform
- [Markdown Guide](https://www.markdownguide.org) — a comprehensive reference
- [Open Markdown Link in New Tab](https://example.com "Hover tooltip text")

Reference-style links:

Here is a [reference link][ref-1] and another [one][ref-2].

[ref-1]: https://example.com "Example Domain"
[ref-2]: https://www.markdownguide.org "Markdown Guide"

---

## 8. Images

Inline style:

![A colorful landscape placeholder](https://picsum.photos/600/200 "A random beautiful landscape")

With link (clickable image):

[![Clickable Image](https://picsum.photos/200/100 "Click to visit")](https://example.com)

---

## 9. Horizontal Rules

Three or more of these create a horizontal rule:

***

---

___

---

## 10. Footnotes

Here is a sentence with a footnote.[^1]

You can add more.[^note] Footnotes appear at the bottom of the document.

[^1]: This is the first footnote with some explanatory text.
[^note]: This footnote uses a custom label instead of a number.

---

## 11. Inline HTML

### Keyboard Keys

Press <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>Delete</kbd> to open the task manager.

Press <kbd>Enter</kbd> to submit. Use <kbd>Shift</kbd> + <kbd>Enter</kbd> for a new line.

### Line Breaks

First line.<br>
Second line (same paragraph, new line).<br>
Third line.

### Other HTML

<abbr title="HyperText Markup Language">HTML</abbr> is great for <abbr title="Cascading Style Sheets">CSS</abbr> integration.

<mark>Highlighted text using the mark tag.</mark>

<details>
<summary>🔽 Click to expand (collapsible section)</summary>

This content is **hidden** by default! It was inside a `<details>` element.

- Hidden item 1
- Hidden item 2

</details>

---

## 12. HTML Entities

| Entity | Code | Renders |
|---|---|---|
| Copyright | `&copy;` | &copy; 2025 |
| Ampersand | `&amp;` | A &amp; B |
| Less Than | `&lt;` | &lt;tag&gt; |
| Greater Than | `&gt;` | 5 &gt; 3 |
| Registered | `&reg;` | &reg; |
| Trademark | `&trade;` | &trade; |
| Euro | `&euro;` | &euro;100 |
| Pound | `&pound;` | &pound;50 |
| Yen | `&yen;` | &yen;1000 |
| Section | `&sect;` | &sect;12.3 |
| Paragraph | `&para;` | &para; paragraph |
| Degree | `&deg;` | 98&deg;F |
| Non-breaking space | `&nbsp;` | word1&nbsp;&nbsp;&nbsp;&nbsp;word2 |

---

## 13. Escaped Characters

Use a backslash `\` to display Markdown special characters literally:

\*This is not italic\*

\**This is not bold\**

\# This is not a heading

\[This is not a link\](https://example.com)

1\. This won't be an ordered list item

\~\~Not strikethrough\~\~

\\ A literal backslash

\`Not inline code\`

---

## 14. Emoji Shortcodes

Many Markdown renderers support emoji via shortcodes:

:rocket: Rocket &nbsp; :star: Star &nbsp; :warning: Warning &nbsp; :white_check_mark: Check &nbsp; :bulb: Idea &nbsp; :fire: Fire &nbsp; :tada: Tada &nbsp; :100: Century

---

## 15. Math (LaTeX) — *Extended Markdown*

Inline math: $E = mc^2$

Block math:

$$
\int_{-\infty}^{\infty} e^{-x^2}\, dx = \sqrt{\pi}
$$

---

> ### ✅ Summary
>
> Markdown is a **lightweight markup language** that lets you write formatted text using a plain-text editor. It is widely used for README files, documentation, forums, and static site generators.

---

*Last updated: 2025 — &copy; Markdown Enthusiast*
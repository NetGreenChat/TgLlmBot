# VS Code Keyboard Shortcuts &mdash; A Complete Reference

## Essential Editing Shortcuts

Press <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>Shift</kbd>&nbsp;+&nbsp;<kbd>P</kbd> to open the <b>Command Palette</b> &mdash; this is your gateway to <i>everything</i> in VS Code. From here, you can search for any command using the `workbench.action` namespace.

> **Tip:** On macOS, replace <kbd>Ctrl</kbd> with <kbd>&#8984;</kbd> (Command) in most shortcuts below.

### Multi-Cursor & Selection

| Shortcut | Action |
|---|---|
| <kbd>Alt</kbd>&nbsp;+&nbsp;<kbd>Click</kbd> | Add a <b>secondary cursor</b> at click position |
| <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>D</kbd> | Select <i>next occurrence</i> of current word |
| <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>Shift</kbd>&nbsp;+&nbsp;<kbd>L</kbd> | Select <b>all occurrences</b> at once |
| <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>Alt</kbd>&nbsp;+&nbsp;<kbd>&uarr;</kbd> | Insert cursor <i>above</i> current line |

---

## Navigation Shortcuts

These shortcuts let you move through your project <b>without touching the mouse</b>:

- <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>P</kbd> &rarr; <i>Quick Open</i> &mdash; fuzzy-find any file by name
- <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>Shift</kbd>&nbsp;+&nbsp;<kbd>F</kbd> &rarr; <b>Search across all files</b>
- <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>G</kbd> &rarr; Go to <i>line number</i>
- <kbd>F12</kbd> &rarr; Go to <b>Definition</b> of symbol under cursor
- <kbd>Shift</kbd>&nbsp;+&nbsp;<kbd>F12</kbd> &rarr; Find <i>all references</i>

> **Note:** Use `F8` &rarr; `Shift+F8` to navigate <b>&darr;</b> and <b>&uarr;</b> through errors and warnings respectively.

## Code Folding & Editing

Use <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>Shift</kbd>&nbsp;+&nbsp;<kbd>[</kbd> to <i>fold</i> the current region, and <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>Shift</kbd>&nbsp;+&nbsp;<kbd>]</kbd> to <b>unfold</b> it. For batch operations, `Ctrl+K` &rarr; `Ctrl+0` folds <i>all regions</i>.

### Line Manipulation

```
Alt + Up/Down    → Move current line up or down
Shift + Alt + ↓  → Copy line down
Ctrl + Shift + K → Delete entire line
Ctrl + /         → Toggle line comment (//)
Ctrl + Shift + A → Toggle block comment (/* */)
```

---

## Customizing Key Bindings

To open the Keyboard Shortcuts editor, use any of these methods:

1. <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>K</kbd> &nbsp;<kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>S</kbd> &mdash; the <i>primary</i> shortcut
2. Command Palette &rarr; type <code>Preferences: Open Keyboard Shortcuts</code>
3. Menu: <b>File</b> &rarr; <b>Preferences</b> &rarr; <b>Keyboard Shortcuts</b>

You can also edit your <code>keybindings.json</code> file directly. Here's an example of remapping a key:

```json
{
  "key": "ctrl+shift+escape",
  "command": "editor.action.formatDocument",
  "when": "editorTextFocus && !editorReadonly"
}
```

---

## Platform-Specific Differences

| Feature | Windows / Linux | macOS |
|---|---|---|
| Command Palette | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>P</kbd> | <kbd>&#8984;</kbd>+<kbd>Shift</kbd>+<kbd>P</kbd> |
| Copy Line | <kbd>Ctrl</kbd>+<kbd>C</kbd> | <kbd>&#8984;</kbd>+<kbd>C</kbd> |
| Terminal | <kbd>Ctrl</kbd>+<kbd>`</kbd> | <kbd>&#8984;</kbd>+<kbd>`</kbd> |
| Sidebar Toggle | <kbd>Ctrl</kbd>+<kbd>B</kbd> | <kbd>&#8984;</kbd>+<kbd>B</kbd> |

> **Pro tip:** Press <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>K</kbd> &rarr; <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>S</kbd> and then click the <b>"Record Keys"</b> icon (the keyboard icon <i>at the far right</i> of the search bar) to discover if a shortcut is already bound to a command.

---

## Frequently Asked Questions

<details>
<summary><b>Click here to expand &mdash; Common questions about VS Code shortcuts</b></summary>

<br>

### Q: How do I reset a keybinding to its default?

Open the Keyboard Shortcuts editor with <kbd>Ctrl</kbd>+<kbd>K</kbd> <kbd>Ctrl</kbd>+<kbd>S</kbd>, right-click the <b>modified</b> entry, and select <i>"Reset Keybinding"</i>. The original binding &mdash; shown in <b>bold</b> &mdash; will be restored.

### Q: Can I use <code>Vim</code> key bindings inside VS Code?

Yes! Install the <code>vscodevim</code> extension from the marketplace. Once enabled, <b>&#8212;</b> yes, that's an em dash &#8212; it works just like in Vim, including commands like `dd`, `yy`, `ci(`, and more. The extension is <i>extremely</i> popular with over 5 million installs.

### Q: What keyboard shortcut opens the integrated terminal?

- **Windows/Linux:** <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>`</kbd> (backtick)
- **macOS:** <kbd>&#8984;</kbd>&nbsp;+&nbsp;<kbd>`</kbd>

You can also use <kbd>Ctrl</kbd>&nbsp;+&nbsp;<kbd>Shift</kbd>&nbsp;+&nbsp;<kbd>`</kbd> to <b>create a new</b> terminal instance.

### Q: How do I see all keyboard shortcuts for a specific extension?

In the Keyboard Shortcuts editor, type the <i>extension name</i> in the search bar. VS Code will filter and show all commands contributed by that extension &mdash; sorted alphabetically with their current bindings.

### Q: Is there a shortcut to toggle word wrap?

Yes: <kbd>Alt</kbd>&nbsp;+&nbsp;<kbd>Z</kbd> toggles word wrap on the <b>current file</b> instantly. No configuration needed.

> **&copy; Note:** These shortcuts are based on the <i>default</i> key bindings. Your actual shortcuts may differ if you (or a theme/extension) have remapped them. Always verify in <code>Keyboard Shortcuts</code> editor.

</details>

---

## Summary Cheat Sheet

Here are the <b>top 10</b> shortcuts every VS Code user should know by heart:

| # | Shortcut | Command |
|---|---|---|
| 1 | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>P</kbd> | Command Palette |
| 2 | <kbd>Ctrl</kbd>+<kbd>P</kbd> | Quick Open file |
| 3 | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F</kbd> | Global Search |
| 4 | <kbd>Ctrl</kbd>+<kbd>,</kbd> | Settings |
| 5 | <kbd>Ctrl</kbd>+<kbd>B</kbd> | Toggle Sidebar |
| 6 | <kbd>Ctrl</kbd>+<kbd>`</kbd> | Toggle Terminal |
| 7 | <kbd>Ctrl</kbd>+<kbd>/</kbd> | Toggle Comment |
| 8 | <kbd>Alt</kbd>+<kbd>&uarr;/&darr;</kbd> | Move Line |
| 9 | <kbd>F12</kbd> | Go to Definition |
| 10 | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>L</kbd> | Select All Occurrences |

> **&#8212;** That's an HTML numeric character reference rendering as an em dash, used here as a visual separator. HTML entities like `&rarr;`, `&copy;`, `&mdash;`, and `&#8212;` are all valid ways to include special characters in your markup!

Master these shortcuts and you'll navigate, edit, and refactor code <b>significantly faster</b> &mdash; all without leaving the keyboard. <i>Happy coding!</i>
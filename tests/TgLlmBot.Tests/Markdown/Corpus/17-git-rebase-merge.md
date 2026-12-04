# Git: настройка и работа с ветками

## Настройка Git

```bash
# Глобальные настройки
git config --global user.name "Ваше имя"
git config --global user.email "you@example.com"
git config --global init.defaultBranch main

# Удобные алиасы
git config --global alias.st status
git config --global alias.co checkout
git config --global alias.br branch
```

---

## Основные команды для работы с ветками

- **Создание и переключение**
  - `git branch feature` — создать ветку
  - `git checkout feature` / `git switch feature` — перейти на ветку
  - `git checkout -b feature` — создать и сразу перейти
  - `git switch -c feature` — то же самое (новый синтаксис)

- **Слияние и обновление**
  - `git merge feature` — влить ветку в текущую
  - `git rebase main` — перенести коммиты поверх `main`
  - `git branch -d feature` — удалить ветку

- **Работа с удалёнными ветками**
  - `git push origin feature` — отправить ветку на remote
  - `git fetch origin` — получить актуальное состояние
  - `git pull --rebase` — pull с rebase (чище история)

---

## Rebase vs Merge

| Критерий | `merge` | `rebase` |
|---|---|---|
| **История** | Создаёт merge-коммит, ветвится | Линейная, без лишних коммитов |
| **Читаемость** | Видно, когда ветки расходились | Чисто, но теряется контекст ветвления |
| **Безопасность** | Не переписывает историю | Переписывает коммиты (опасно для push) |
| **Конфликты** | Решаются один раз при merge | Могут возникнуть на каждом коммите |
| **Когда использовать** | Вливание в `main`/`develop` | Обновление своей ветки от `main` |

### Графически

```
# merge
main:    A — B ————— E
                   /
feature:      C — D

# rebase (feature перенесён поверх B)
main:    A — B — C' — D'
```

### Золотое правило

> **Никогда не делай rebase публичных веток**, над которыми работают другие. Если уже сделал — нужен `git push --force-with-lease`.

---

## Типичный workflow

1. `git switch -c feature/login` — создать ветку
2. Делать коммиты
3. `git fetch origin && git rebase origin/main` — подтянуть актуальный main
4. Решить конфликты (если есть), `git rebase --continue`
5. `git push origin feature/login` — отправить PR
6. После merge — `git branch -d feature/login`
# FAQ: 50 вопросов и ответов про Linux

---

1. **Что такое Linux?**
Linux — это семейство Unix-подобных операционных систем на базе ядра Linux, созданного Линусом Торвальдсом в 1991 году. В отличие от Windows или macOS, Linux распространяется свободно и имеет открытый исходный код. Основные дистрибутивы включают Ubuntu, Fedora, Debian и Arch Linux.

2. **Чем дистрибутив Linux отличается от ядра Linux?**
Ядро Linux — это лишь ядро операционной системы, управляющее железом и процессами. Дистрибутив — это полный набор: ядро, оболочка, графическая среда, пакетный менеджер и утилиты. Например, Ubuntu использует ядро Linux, но добавляет свой установщик, пакетный менеджер `apt` и оболочку GNOME.

3. **Как установить Linux на компьютер?**
Скачайте ISO-образ дистрибутива с официального сайта, запишите его на USB-накопитель с помощью `dd` или программы like Rufus. Загрузитесь с USB через BIOS/UEFI и следуйте инструкциям установщика.

```bash
dd if=ubuntu.iso of=/dev/sdX bs=4M status=progress
```

4. **Какой дистрибутив Linux выбрать новичку?**
Для начинающих лучше всего подходят Ubuntu, Linux Mint или Fedora Workstation — у них интуитивный интерфейс, большое сообщество и подробная документация. Ubuntu особенно популярна благодаря обилию教程 и совместимости с большинством оборудования.

5. **Что такое терминал в Linux?**
Терминал (консоль) — это программа для ввода команд, управляемых оболочкой (shell).最常用的 терминалы: GNOME Terminal, Konsole, Alacritty. По умолчанию открывается оболочкой Bash (`bash`) или Zsh (`zsh`).

6. **Как открыть терминал в Linux?**
В большинстве дистрибутивов с GUI можно нажать `Ctrl+Alt+T`. Также терминал можно найти в меню приложений или запустить через командную строку. На текстовой консоли терминал доступен после входа в систему.

7. **Что такое Bash?**
Bash (Bourne Again Shell) — это最常用的 командная оболочка для Linux и macOS. Она позволяет выполнять команды, запускать скрипты и автоматизировать задачи. По умолчанию используется во многих дистрибутивах Linux.

8. **Как посмотреть текущую директорию?**
Используйте команду `pwd` (print working directory). Она выводит полный путь к текущей рабочей директории.

```bash
pwd
# /home/user/documents
```

9. **Как изменить директорию?**
Используйте команду `cd` (change directory). Например, `cd /home` перейдёт в домашнюю директорию пользователя, а `cd ..` — на уровень выше.

```bash
cd /etc
cd ~
cd ../..
```

10. **Как создать папку?**
Используйте команду `mkdir` (make directory). Для создания вложенных структур используйте флаг `-p`.

```bash
mkdir my_folder
mkdir -p parent/child/grandchild
```

11. **Как удалить папку?**
Для пустой папки используйте `rmdir`, для непустой — `rm -r`. Будьте осторожны: `rm -rf` удаляет всё безвозвратно.

```bash
rmdir empty_folder
rm -r my_folder
rm -rf folder  # осторожно!
```

12. **Как создать файл?**
Используйте `touch` для создания пустого файла или перенаправление `>`. Также можно использовать текстовый редактор вроде `nano` или `vim`.

```bash
touch file.txt
echo "content" > file.txt
nano newfile.txt
```

13. **Как удалить файл?**
Используйте команду `rm` (remove). Для подтверждения удаления каждого файла используйте флаг `-i`.

```bash
rm file.txt
rm -i *.log  # спросит подтверждение для каждого .log файла
```

14. **Как скопировать файл или папку?**
Используйте `cp` для файлов и `cp -r` для папок. Флаг `-a` сохраняет права и атрибуты.

```bash
cp file.txt backup.txt
cp -r folder1 folder2
cp -a /etc/config /backup/config
```

15. **Как переместить или переименовать файл?**
Используйте `mv` (move). Если целевой путь — файл, это переименование; если директория — перемещение.

```bash
mv old.txt new.txt
mv file.txt /home/user/docs/
```

16. **Как посмотреть содержимое файла?**
Используйте `cat` (вывести всё сразу), `less` (постранично) или `head`/`tail` (начало/конец). `less` удобнее для больших файлов.

```bash
cat file.txt
less large_file.log
head -n 20 file.txt
tail -n 20 file.txt
```

17. **Как искать текст в файле?**
Используйте `grep` — мощную утилиту для поиска по шаблону. Флаг `-i` игнорирует регистр, `-r` ищет рекурсивно.

```bash
grep "error" logfile.txt
grep -ri "pattern" /path/to/dir
grep -c "word" file.txt  # подсчёт совпадений
```

18. **Как изменить права доступа к файлу?**
Используйте `chmod` (change mode). Права можно задавать символически (`u+x`) или числом (`755`).

```bash
chmod +x script.sh
chmod 755 file  # rwxr-xr-x
chmod 644 file  # rw-r--r--
```

19. **Что означают числа в `chmod`?**
Каждая цифра представляет три бита: чтение (4), запись (2), выполнение (1). `755` = владелец: `rwx` (7), группа: `r-x` (5), остальные: `r-x` (5).

20. **Как сменить владельца файла?**
Используйте `chown` (change owner). Флаг `-R` применяет изменения рекурсивно.

```bash
chown user file.txt
chown user:group file.txt
chown -R www-data:www-data /var/www
```

21. **Что такое `sudo`?**
`sudo` (SuperUser DO) позволяет выполнять команды с правами суперпользователя (root). Это безопаснее, чем работать напрямую под root, так как каждый вызов логируется. Для добавления пользователя в группу sudo используйте `usermod -aG sudo username`.

22. **Как стать root-пользователем?**
Используйте `su -` (switch user) или `sudo -i`. Для смены пароля root используйте `sudo passwd root`.

```bash
su -
sudo -i
sudo passwd root
```

23. **Как установить программу в Ubuntu/Debian?**
Используйте пакетный менеджер `apt`. Перед установкой обновите список пакетов.

```bash
sudo apt update
sudo apt install package_name
sudo apt remove package_name
sudo apt autoremove  # удалить неиспользуемые зависимости
```

24. **Как установить программу в Fedora?**
В Fedora используется `dnf` (или `yum` в старых версиях).

```bash
sudo dnf install package_name
sudo dnf remove package_name
sudo dnf search keyword
```

25. **Как установить программу в Arch Linux?**
В Arch используется `pacman`.

```bash
sudo pacman -Syu          # обновить систему
sudo pacman -S package    # установить
sudo pacman -R package    # удалить
```

26. **Как обновить все пакеты в системе?**
В Debian/Ubuntu: `sudo apt update && sudo apt upgrade`. В Fedora: `sudo dnf upgrade`. В Arch: `sudo pacman -Syu`.

27. **Что такое пакетный менеджер?**
Пакетный менеджер — это система автоматической установки, обновления и удаления программного обеспечения. Примеры: `apt` (Debian/Ubuntu), `dnf` (Fedora), `pacman` (Arch), `zypper` (openSUSE).

28. **Как посмотреть, какие пакеты установлены?**
В Debian/Ubuntu: `dpkg -l` или `apt list --installed`. В Fedora: `dnf list installed`. В Arch: `pacman -Q`.

```bash
dpkg -l | grep package_name
dnf list installed
pacman -Q
```

29. **Как найти информацию о пакете?**
В Debian/Ubuntu: `apt show package_name`. В Fedora: `dnf info package_name`. В Arch: `pacman -Si package_name`.

30. **Что такое SSH и как подключиться к удалённому серверу?**
SSH (Secure Shell) — протокол для безопасного удалённого доступа. Подключение: `ssh user@host`. Для входа по ключу используйте `ssh-copy-id`.

```bash
ssh user@192.168.1.100
ssh -i ~/.ssh/mykey user@server
ssh-copy-id user@server
```

31. **Как настроить SSH-ключи?**
Сгенерируйте пару ключей с помощью `ssh-keygen`, затем скопируйте публичный ключ на сервер.

```bash
ssh-keygen -t ed25519 -C "your_email@example.com"
ssh-copy-id user@server
```

32. **Как посмотреть сетевые интерфейсы и IP-адрес?**
Используйте `ip addr` (современная замена `ifconfig`) или `hostname -I`.

```bash
ip addr show
hostname -I
ifconfig  # если установлен net-tools
```

33. **Как проверить, доступен ли хост?**
Используйте `ping` для отправки ICMP-запросов или `curl`/`wget` для проверки HTTP.

```bash
ping -c 4 google.com
curl -I https://example.com
```

34. **Как посмотреть, какие порты открыты?**
Используйте `ss` (современная замена `netstat`) или `netstat -tlnp`.

```bash
ss -tlnp
netstat -tlnp
ss -tuln  # все TCP/UDP порты
```

35. **Как посмотреть запущенные процессы?**
Используйте `ps aux` (все процессы) или `top`/`htop` (интерактивный монитор).

```bash
ps aux | grep process_name
top
htop  # если установлен
```

36. **Как завершить процесс?**
Используйте `kill` с PID процесса или `killall` с именем. `kill -9` — принудительное завершение.

```bash
ps aux | grep firefox
kill 1234          # по PID
killall firefox    # по имени
kill -9 1234       # принудительно
```

37. **Что такое systemd и как управлять службами?**
`systemd` — система инициализации и менеджер служб. Управление сервисами через `systemctl`.

```bash
sudo systemctl start nginx
sudo systemctl stop nginx
sudo systemctl restart nginx
sudo systemctl enable nginx   # автозапуск
sudo systemctl status nginx
```

38. **Как посмотреть логи системы?**
Используйте `journalctl` для логов systemd или читайте файлы в `/var/log/`.

```bash
journalctl -u nginx          # логи службы
journalctl -f                # follow (как tail -f)
journalctl --since "1 hour ago"
cat /var/log/syslog
```

39. **Как посмотреть использование диска?**
Используйте `df -h` (свободное место) и `du -sh` (размер файлов/папок).

```bash
df -h
du -sh /home/user/*
du -sh * | sort -rh | head -10  # топ-10 самых больших
```

40. **Как посмотреть использование памяти?**
Используйте `free -h` или `cat /proc/meminfo`.

```bash
free -h
free -h | grep Mem
cat /proc/meminfo | head -5
```

41. **Как архивировать файлы?**
Используйте `tar` для создания архивов. Флаги: `-c` (создать), `-x` (извлечь), `-z` (gzip), `-v` (подробно), `-f` (файл).

```bash
tar -czvf archive.tar.gz /path/to/folder
tar -xzvf archive.tar.gz           # извлечь
tar -tzvf archive.tar.gz           # список содержимого
```

42. **Как использовать zip и unzip?**
Для zip-архивов используйте `zip` и `unzip`.

```bash
zip -r archive.zip folder/
unzip archive.zip
unzip archive.zip -d /target/dir
```

43. **Как скачать файл из интернета?**
Используйте `wget` или `curl`.

```bash
wget https://example.com/file.tar.gz
curl -O https://example.com/file.tar.gz
curl -L -o file.tar.gz https://url  # следовать редиректам
```

44. **Как автоматизировать задачи с помощью cron?**
`cron` — планировщик задач. Редактируйте расписание через `crontab -e`. Формат: `минута час день_месяца месяц день_недели команда`.

```bash
crontab -e
# 0 2 * * * /home/user/backup.sh  # каждый день в 2:00
crontab -l  # список задач
```

45. **Что такое переменные окружения?**
Переменные окружения — это именованные значения, доступные процессам. Просмотр: `env` или `printenv`. Установка: `export VAR=value`.

```bash
echo $HOME
export PATH=$PATH:/new/path
printenv | grep PATH
```

46. **Как написать простой bash-скрипт?**
Создайте файл, добавьте shebang `#!/bin/bash`, сделайте исполняемым через `chmod +x`.

```bash
#!/bin/bash
echo "Hello, World!"
name="User"
echo "Welcome, $name"
```

```bash
chmod +x script.sh
./script.sh
```

47. **Как использовать конвейеры (pipes)?**
Символ `|` передаёт вывод одной команды как ввод другой. Пример: `cat file | grep "error" | wc -l`.

```bash
ps aux | grep nginx
cat access.log | awk '{print $1}' | sort | uniq -c | sort -rn
```

48. **Что такое перенаправление ввода/вывода?**
`>` перенаправляет вывод (перезапись), `>>` — добавление, `2>` — ошибки, `<` — ввод из файла.

```bash
command > output.txt        # stdout в файл
command >> output.txt       # добавить в файл
command 2> errors.txt       # stderr в файл
command > all.txt 2>&1      # stdout и stderr вместе
```

49. **Как монтировать дисковые разделы?**
Используйте `mount` для временного монтирования и `/etc/fstab` для постоянного. Перед монтированием проверьте разделы через `lsblk`.

```bash
lsblk
sudo mount /dev/sdb1 /mnt/point
sudo umount /mnt/point
# Добавить в /etc/fstab для автомонтирования
```

50. **Где читать документацию по Linux?**
Используйте `man` (manual) для справочных страниц любой команды. Также полезны `info`, `/usr/share/doc/` и онлайн-ресурсы: Arch Wiki, Ubuntu Documentation, Stack Exchange.

```bash
man ls
man -k keyword   # поиск по ключевым словам
info coreutils
```
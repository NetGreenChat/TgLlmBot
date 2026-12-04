# Установка Docker на Ubuntu

## 1. Обновите список пакетов

```bash
sudo apt-get update
```

## 2. Установите пакеты для репозитория по HTTPS

```bash
sudo apt-get install \
    ca-certificates \
    curl \
    gnupg \
    lsb-release
```

## 3. Добавьте GPG-ключ Docker

```bash
sudo mkdir -p /etc/apt/keyrings
curl -fsSL https://download.docker.com/linux/ubuntu/gpg | sudo gpg --dearmor -o /etc/apt/keyrings/docker.gpg
```

## 4. Настройте репозиторий

```bash
echo \
  "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.gpg] https://download.docker.com/linux/ubuntu \
  $(lsb_release -cs) stable" | sudo tee /etc/apt/sources.list.d/docker.list > /dev/null
```

## 5. Установите Docker

```bash
sudo apt-get update
sudo apt-get install docker-ce docker-ce-cli containerd.io docker-compose-plugin
```

## 6. Проверьте установку

```bash
sudo docker run hello-world
```

## 7. (Опционально) Настройте запуск без sudo

```bash
sudo usermod -aG docker $USER
newgrp docker
```

После этого перелогиньтесь, чтобы изменения вступили в силу.
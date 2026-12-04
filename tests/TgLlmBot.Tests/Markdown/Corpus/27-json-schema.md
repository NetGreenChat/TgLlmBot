## JSON-схема пользователя

```json
{
  "$schema": "http://json-schema.org/draft-07/schema#",
  "title": "User",
  "type": "object",
  "required": ["id", "username", "email"],
  "properties": {
    "id": {
      "type": "integer",
      "description": "Уникальный идентификатор"
    },
    "username": {
      "type": "string",
      "minLength": 3,
      "maxLength": 32,
      "pattern": "^[a-zA-Z0-9_]+$"
    },
    "email": {
      "type": "string",
      "format": "email"
    },
    "firstName": {
      "type": "string"
    },
    "lastName": {
      "type": "string"
    },
    "age": {
      "type": "integer",
      "minimum": 0,
      "maximum": 150
    },
    "role": {
      "type": "string",
      "enum": ["admin", "moderator", "user"]
    },
    "isActive": {
      "type": "boolean"
    },
    "createdAt": {
      "type": "string",
      "format": "date-time"
    }
  },
  "additionalProperties": false
}
```

## Пример валидного JSON

```json
{
  "id": 42,
  "username": "john_doe",
  "email": "john.doe@example.com",
  "firstName": "John",
  "lastName": "Doe",
  "age": 30,
  "role": "user",
  "isActive": true,
  "createdAt": "2024-01-15T10:30:00Z"
}
```

## Описание полей

- **id** — уникальный числовой идентификатор пользователя (обязательное)
- **username** — логин: от 3 до 32 символов, только латиница, цифры и `_` (обязательное)
- **email** — адрес электронной почты в формате email (обязательное)
- **firstName** — имя пользователя (опциональное)
- **lastName** — фамилия пользователя (опциональное)
- **age** — возраст, от 0 до 150 (опциональное)
- **role** — роль: `admin`, `moderator` или `user` (опциональное)
- **isActive** — флаг активности учётной записи (опциональное)
- **createdAt** — дата и время создания аккаунта в формате ISO 8601 (опциональное)
# Схема PostgreSQL

Миграция `InitialOrganizations` создаёт таблицу организаций. База проверяет непустое имя, положительную версию и порядок дат. EF Core включает исходную версию в условие обновления строки и сообщает о конфликте, если между чтением и сохранением строка изменилась.

```mermaid
erDiagram
  organizations {
    uuid id PK
    varchar name
    timestamptz created_at
    timestamptz updated_at
    int version
  }
```

Миграции применяются отдельной командой. Проверка `/health/ready` подтверждает доступ к таблице и отсутствие неприменённых миграций.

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
  AspNetUsers {
    uuid Id PK
    varchar Email
    varchar NormalizedEmail UK
    varchar DisplayName
    boolean IsCandidate
  }
  memberships {
    uuid id PK
    uuid organization_id FK
    uuid user_id FK
    varchar role
  }
  organizations ||--o{ memberships : has
  AspNetUsers ||--o{ memberships : has
```

Миграция `IdentityAndMemberships` добавляет пользователей Identity с уникальным нормализованным email и членства с ключом уникальности по организации, пользователю и роли. Служебные роли задаются в контексте членства. Кандидатский аккаунт глобален.

Миграции применяются отдельной командой. Проверка `/health/ready` подтверждает доступ к таблице и отсутствие неприменённых миграций.

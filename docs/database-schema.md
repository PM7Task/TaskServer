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
  departments {
    uuid id PK
    uuid organization_id FK
    uuid parent_id FK
    varchar name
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
  refresh_sessions {
    uuid id PK
    uuid user_id FK
    uuid membership_id FK
    timestamptz expires_at
    timestamptz revoked_at
  }
  refresh_tokens {
    varchar hash PK
    uuid session_id FK
    timestamptz consumed_at
  }
  organizations ||--o{ memberships : has
  organizations ||--o{ departments : has
  departments o|--o{ departments : parent
  AspNetUsers ||--o{ memberships : has
  AspNetUsers ||--o{ refresh_sessions : authenticates
  memberships o|--o{ refresh_sessions : scopes
  refresh_sessions ||--o{ refresh_tokens : rotates
```

Миграция `IdentityAndMemberships` добавляет пользователей Identity с уникальным нормализованным email и членства с ключом уникальности по организации, пользователю и роли. Служебные роли задаются в контексте членства. Кандидатский аккаунт глобален.

Миграция `RefreshSessions` добавляет сессии, хеши токенов и события безопасности. Уникальный частичный индекс разрешает один неиспользованный refresh token на сессию. Ротация блокирует строку сессии, а повторное использование потреблённого токена отзывает сессию и создаёт событие аудита в одной транзакции.

Миграция `AccountWorkflowsAndAudit` добавляет хешированные одноразовые гранты приглашений и восстановления. У гранта есть срок действия и метка потребления. События безопасности содержат код, результат, время, UUID затронутого пользователя и сессии, контекст организации и идентификатор трассировки, если они известны. Администратору доступны события активной организации.

Миграция `OrganizationDepartments` добавляет подразделения с версией и составным внешним ключом `(organization_id, parent_id)`. PostgreSQL не позволяет указать родителя из другой организации. При изменении дерева сервер блокирует строку организации и проверяет предков, чтобы предотвратить циклы при параллельных запросах.

Миграция `OrganizationCatalogs` создаёт отдельные таблицы `legal_entities`, `brands` и `regions`. Каждая запись содержит владельца `organization_id`, имя, необязательный локальный код, даты и версию. Чтение фильтруется по активной организации, изменения проверяют версию записи.

Миграции `ScopedMemberships` и `MembershipRevocationTimestamp` добавляют активность, дату отзыва, версию и nullable `department_id` для членства. Внешний ключ привязывает подразделение к той же организации. Сессия хранит версию выбранного членства. Существующим служебным сессиям миграция выставляет начальную версию 1.

Миграция `AccountPreferences` создаёт `user_preferences` с одной записью на пользователя. Настройки содержат язык, часовой пояс и флаги доставки. Первое изменение создаёт строку, повторные частичные изменения сериализуются по строке пользователя.

Миграция `CandidateProfilesAndConsents` добавляет глобальный кандидатский профиль с телефоном и метаданными резюме, а также отдельные строки истории согласий. Частичный уникальный индекс допускает одно активное согласие на пользователя и назначение. Отзыв сохраняет запись и её даты.

Миграция `PublicVacancies` создаёт `vacancies` с обязательной ссылкой на организацию, версией, публичным описанием и датами согласования и публикации. Ограничения PostgreSQL проверяют зарплатный диапазон и порядок согласования и публикации. Индексы ускоряют выборку по организации, состоянию и дате изменения.

Миграция `VacancyLifecycleDetails` добавляет `approval_rejection_reason` и `closed_at`. Эти поля допускают NULL, поэтому сохранённые ранее вакансии сохраняют своё состояние. Поля используются для текущего цикла согласования и публикации.

Миграции применяются отдельной командой. Проверка `/health/ready` подтверждает доступ к таблице и отсутствие неприменённых миграций.

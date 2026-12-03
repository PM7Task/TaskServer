# Матрица компетенций backend

Адаптация исходных компетенций TypeScript для C# и .NET. Компетенция 24 рекомендуется. Статус фиксируется после проверки.

| № | Исходный навык | Критерий для C#/.NET | Статус | Доказательство | Первая проверка | Повторная проверка |
|---:|---|---|---|---|---|---|
| 1 | Среда и инструменты | .NET CLI, SDK, IDE, restore/build/run, docker compose | TODO | — | — | — |
| 2 | Git и качество кода | PR, .editorconfig, dotnet format, CI, analyzers | TODO | — | — | — |
| 3 | Типы и strict mode | nullable refs, value/reference types, enums, warnings, compile tests | PASS | `Directory.Build.props`, `Money`, `UserRole` | Release без предупреждений | Unit и API-проверки прошли |
| 4 | Функции, generics, utility types | generic result/paging, records, LINQ, delegates, extension methods, constraints | TODO | — | — | — |
| 5 | Объекты и доменное моделирование | entities/value objects, state invariants, domain unit tests | TODO | — | — | — |
| 6 | Event loop и асинхронность | отличие CLR thread pool/Task от JS event loop, async I/O, cancellation, no sync-over-async | TODO | — | — | — |
| 7 | Ошибки и ресурсы | exception middleware, using/await using, IDisposable, timeout tests | TODO | — | — | — |
| 8 | HTTP и REST | status codes, REST, pagination, idempotency, integration tests | TODO | — | — | — |
| 9 | Framework и routing | ASP.NET Controllers, endpoint routing, model binding | TODO | — | — | — |
| 10 | Middleware, hooks, ошибки | middleware, filters, exception handler, correlation | TODO | — | — | — |
| 11 | Runtime validation | DTO validation + domain invariants, invalid payload tests | TODO | — | — | — |
| 12 | Configuration, secrets | Options validate on start, env/user-secrets, no secret commits | TODO | — | — | — |
| 13 | Modules, DI | Clean Architecture, lifetimes, dependency/architecture tests | PASS | ADR 0001, `LayerDependenciesTests` | 5 архитектурных проверок | CI для BE-004 прошёл |
| 14 | SQL и моделирование | ERD, keys/indexes, SQL queries and explain | TODO | — | — | — |
| 15 | ORM, migrations | EF Core, versioned migrations, migration smoke test | PASS | `PostgresMigrationTests`, миграции EF Core | Нативный PostgreSQL 17.12 | CI с Testcontainers для BE-004 прошёл |
| 16 | Транзакции, конкурентность | row version, unique constraints, atomic outbox, race tests | TODO | — | — | — |
| 17 | Аутентификация | Identity, JWT, refresh rotation/revoke | PASS | `AuthController`, `AuthSessionTests`, `AccountWorkflowTests` | JWT, refresh и отзыв проверены на PostgreSQL | Приглашения и восстановление проверены по HTTP на Kestrel |
| 18 | Авторизация | RBAC, policies, tenant and object-level denial tests | TODO | — | — | — |
| 19 | Защита API | rate limit, mass assignment, validation, PII redaction | TODO | — | — | — |
| 20 | HTTP clients и устойчивость | HttpClientFactory, retries/timeouts/breaker, failure tests | TODO | — | — | — |
| 21 | Очереди, фоновые задачи | durable outbox/worker, retry/dead letter, restart recovery | TODO | — | — | — |
| 22 | Кэширование | Redis keys/TTL/invalidation/fallback, test isolation | TODO | — | — | — |
| 23 | OpenAPI, совместимость | schema JSON, DTO contract checks, v1 versioning, diff CI | IN_PROGRESS | `docs/openapi.json`, `docs/openapi-planned.json`, CI | Проверка схемы и параметров путей прошла | Android-приёмка впереди |
| 24 | WebSocket/SSE (рекомендуется) | SignalR hub + auth/reconnect tests, explain transport | TODO | — | — | — |
| 25 | Unit tests | xUnit domain/use-case tests | TODO | — | — | — |
| 26 | Integration и API tests | WebApplicationFactory, PostgreSQL Testcontainers, negative access | TODO | — | — | — |
| 27 | Логи, метрики, трассировка | OTel + ILogger + correlation, trace evidence | TODO | — | — | — |
| 28 | Профилирование, нагрузка | k6 actual run and EXPLAIN baseline, p95 report | TODO | — | — | — |
| 29 | Docker, CI/CD, эксплуатация | Docker Compose, CI, backup/restore, runbook | TODO | — | — | — |
| 30 | Итоговый сервис | deployed API, 5-role E2E with Android, demo documentation | TODO | — | — | — |

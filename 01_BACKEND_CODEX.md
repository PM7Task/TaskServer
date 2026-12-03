# SmartHire Backend — техническое задание и план для Codex
Версия 1.0 | 03.12.2026 | Репозиторий `SmartHire.API` | Статус: план реализации

## 0. Инструкция агенту
Ты — senior C# backend engineer, архитектор и QA проекта SmartHire для колледжа. Создай работоспособный сервер полного цикла найма на ASP.NET Core Web API. Обязателен файл `docs/SHARED_CONTRACT.md` (03_SHARED_CONTRACT.md из комплекта): в нём FR01–FR16, роли, состояния, маршруты, DTO, интеграционные правила и E2E01–06. Если файла нет — зафиксируй блокер и не изобретай контракт. Исходная концепция PDF — первоисточник функционала; если она доступна в repo, проверь расхождения. Не заменяй сервер Firebase/Supabase, Node.js, TypeScript или моками.

Сначала изучи git status, существующие файлы, README, SDK и конфигурацию. Не удаляй чужие изменения, не переписывай работающую архитектуру без ADR; если repo пуст, создай структуру ниже. Не коммить секреты, не выполняй destructive database commands в неизвестной среде, не отправляй данные внешним сервисам без конфигурации. Используй только синтетические данные. Закрепи совместимые стабильные версии SDK/packages, не устанавливай preview без причины. Уважай ограничения окружения; если команда недоступна — BLOCKED, указать реальную ошибку.

Сформируй `AGENTS.md` с этими правилами, `docs/backlog.md`, `docs/requirements-traceability.md`, `docs/backend-matrix.md`, `docs/progress.md`. Выполняй S0 → S5 по вертикальным срезам, не делай гигантский scaffold без работающего сценария. В каждом срезе: контракт → код → миграция → unit/integration/security tests → build → документация. Продолжай следующие независимые задачи, если часть заблокирована. Не помечай PASS, пока тест не запущен успешно; не удаляй failing tests для зелёной сборки. В конце каждого этапа сообщи файлы, endpoints, миграции, фактические команды/результаты, невыполненное, следующий ID; не объявляй полный продукт после MVP. Критерии shared contract обязательны.

## 1. Стек и архитектура
- .NET 10 LTS, C# 14, ASP.NET Core Controllers + `[ApiController]`, nullable enabled, analyzers, async/await + CancellationToken. EF Core 10 и совместимый Npgsql; PostgreSQL; ASP.NET Core Identity + policy authorization; Microsoft.AspNetCore.OpenApi + совместимый Swagger UI; System.Text.Json; встроенный DI и Options validation. Redis (cache), durable transactional outbox + BackgroundService/worker (очередь); при необходимости отдельный брокер по ADR. S3-compatible private storage (локальный MinIO или эквивалент), scanner adapter (например ClamAV), SignalR, FCM HTTP v1 adapter, email adapter, webhook dispatcher. OpenTelemetry + structured ILogger, xUnit, WebApplicationFactory, Testcontainers (реальный PostgreSQL), k6, Docker Compose, GitHub Actions. Не вводить MediatR или generic repository только ради паттерна: use-case services допустимы.
- Модульный монолит, слои Domain, Application, Infrastructure, API. Domain не зависит от EF/HTTP. Application содержит use cases, DTO, интерфейсы, validation; Infrastructure реализует Identity, persistence, storage, jobs, integrations; API composition root, controllers, policies, filters/middleware. API может ссылаться на Infrastructure для композиции. Модули по предметной области, зависимости между модулями только через явные контракты.

```text
SmartHire.API/
  SmartHire.sln (или .slnx)
  global.json / Directory.Build.props / Directory.Packages.props
  src/SmartHire.Domain/
  src/SmartHire.Application/
  src/SmartHire.Infrastructure/
  src/SmartHire.Api/
  src/SmartHire.Worker/            # отдельный host при необходимости
  tests/SmartHire.UnitTests/
  tests/SmartHire.IntegrationTests/
  tests/SmartHire.ArchitectureTests/
  tests/load/
  docs/SHARED_CONTRACT.md
  docs/openapi.json
  docs/adr/ docs/diagrams/ docs/test-reports/
  scripts/ .github/workflows/
  Dockerfile / compose.yaml / .env.example / README.md / AGENTS.md
```

Модули: Identity, Organizations, Vacancies, Candidates, Applications, Interviews, Assessments, Communications, Offers, Documents, Onboarding, Analytics, Notifications, Administration, Integrations, Audit. Изолировать публичные DTO от staff DTO. Не возвращать Entity напрямую. `IClock`/TimeProvider, `ICurrentUser`, `ITenantContext`, `IFileStore`, `INotificationSender`, `IEmailSender`, `IEventPublisher`, `IUnitOfWork` по необходимости. Не использовать in-memory persistence для production. API contract versioning `/api/v1`; schema generation and diff в CI.

## 2. Модель данных и ограничения
Схема ниже логическая; Codex проектирует ключи/связи, миграции, ERD и индексы. Все tenant-owned сущности содержат OrganizationId, tenant-aware FK/unique where appropriate, timestamps UTC, concurrency version на изменяемых объектах. Кандидатский глобальный аккаунт и его профиль отделены от tenant-specific записи кандидата (импортированные HR-профили не требуют аккаунта). Контактные совпадения — подсказка, не автоматический merge. Мягкое удаление не заменяет privacy deletion. Запрет cascading удаления критичной истории без политики.

| Группа | Сущности/таблицы и ограничения |
|---|---|
| Identity | Identity users/roles, refresh_sessions (token hash, family, expiry, revoked), invitations (hash, expiry, one-time), security_events, user_preferences; email normalized unique, password hash через Identity |
| Tenants | organizations, legal_entities, departments (parent), brands, regions, memberships, membership_permissions; membership unique по контексту, допустимость department/role проверять |
| Candidates | profiles, candidates (organizationId, optional userId), candidate_contacts, skills, experience, tags, candidate_tags, candidate_segments, reserve_entries, consents, merge_history, privacy_requests; сохранять provenance/consent |
| Vacancies | vacancies, vacancy_criteria, vacancy_assignments, vacancy_approvals, vacancy_publications, sources, templates/template_versions; salary range, currency, status, index tenant/status/updatedAt |
| Pipeline | pipelines, pipeline_stages (canonical, SLA, order), stage_transitions, applications, stage_history, application_transfers; одна активная заявка на candidate/vacancy; историю писать вместе с переходом |
| Interviews | interviews, interview_participants, interview_slots, slot_bookings, question_sets, evaluation_rounds, interview_evaluations, evaluation_scores; уникальный active slot booking, scores range, unique evaluator+round |
| Assessments | assessment_templates, assessment_assignments, assessment_answers, assessment_reviews, assessment_scores; тип, срок, state, критерии |
| Communications | message_templates, messages, message_deliveries, replies, comments, mentions, follow_up_tasks; отделять private/public visibility |
| Offers | offers, offer_versions, offer_approvals, offer_responses; одна текущая версия, один успешный ответ, money minor units |
| Docs | documents, document_links, scan_results; random storage key, checksum, size, owner/purpose, retention; файл не хранить в открытом каталоге |
| Onboarding | onboardings, onboarding_tasks, onboarding_contacts, probation_feedback; unique accepted offer/active onboarding, outcome timestamps |
| Operations | notifications, device_tokens, notification_preferences, outbox_messages, delivery_attempts, idempotency_records, audit_logs, retention_policies, integration_configs, webhook_deliveries, source_costs; indexes status/nextAttemptAt, tenant/date |

Index review через EXPLAIN ANALYZE без реальных PII, pagination bounded; projection + AsNoTracking, избегать N+1. Транзакции: transition+history+audit+outbox; booking+unique constraint; accept offer+onboarding+audit+outbox; started+hired; candidate merge+references+audit. Optimistic concurrency + 409; DB constraints обязательны, не только `if`. Outbox processing claim безопасен при нескольких workers, retries backoff/jitter, dead-letter state, идемпотентные consumer, graceful shutdown.

## 3. Backlog и этапы
Каждый пункт — отдельная задача с тестами и ссылкой на FR. Приоритет P0 = обязательный для соответствующего этапа; P1 = обязательный к полному релизу; P2 = рекомендуемый навык (не отменяет FR). Все стадии до S5 входят в план.

### S0 — foundation и контракт
- [ ] BE-001 P0: инвентаризация SDK/репозитория, ADR архитектуры, solution, package pinning, nullable/warnings, .editorconfig, lint/format, Git ignore. FR13.
- [ ] BE-002 P0: доменные типы, enum, Result/ProblemDetails, DTO naming, validation, base services/time provider, architecture tests; OpenAPI skeleton для всех маршрутов shared, examples и versioning. FR13.
- [ ] BE-003 P0: PostgreSQL + EF mappings/migration, local compose (DB, Redis, storage, scanner), health live/ready, config validation, `.env.example`, secrets via env/user-secrets. FR12/13.
- [ ] BE-004 P0: базовый CI restore/build/test/format, test fixtures/test database, seed синтетических 2 организаций и 5 ролей (вторая для изоляции), password from env, idempotent seed только dev/test. FR01/15.
- Gate: чистый build, миграция на пустой БД, health, OpenAPI импортируется; документированный запуск; нет секретов.

### S1 — Identity, tenant, vacancy, profile
- [ ] BE-005 P0: Identity registration candidate-only, login, reset (одноразовый token, dev delivery sink), invite staff, lockout/rate limit, access JWT, rotating refresh, hashed tokens, replay revokes family, logout/logout-all/session revoke, switch-context; security audit. FR01/12.
- [ ] BE-006 P0: организации/юрлица/подразделения/регионы/бренды, memberships, RBAC + resource policies, active context, cross-tenant isolation, role field whitelist. FR01/12/15.
- [ ] BE-007 P0: profile/me, preferences, consents, candidate contact/resume metadata; public vacancy list/detail, search/filter/pagination. FR02/03/14.
- [ ] BE-008 P0: vacancy template, requirements/criteria/assignments, draft → submit → approve → publish, reject reason, pause/reopen/close/archive, publications/source tracking. Manager approves, HR publishes. FR02.
- Gate: 5 demo users can login, unauthorized object tests, publish visible only if approved, public DTO no private data, OpenAPI updated.

### S2 — applications and pipeline (MVP)
- [ ] BE-009 P0: candidate apply/withdraw, HR create/import candidate and application, unique constraints, idempotency, my applications/read status/timeline. FR03/04.
- [ ] BE-010 P0: candidate search/tag/reserve/segments, duplicate hints, audited merge with conflict policy, transfer between vacancies without loss. FR03/16.
- [ ] BE-011 P0: configurable pipeline templates/stages/allowed transitions, canonical mapping, assignee/SLA, history, rejection reason, manager shortlist/decision permissions, bulk operation with per-item outcomes. FR04/15.
- [ ] BE-012 P0: task feed for each role, application detail restricted by object, audit events, transactional outbox base, in-app notification records for status and new application. FR01/11/13/14.
- Gate: HR creates vacancy, manager approves, candidate applies, HR advances to interview; history/audit match; invalid transition/duplicate/cross-tenant tests pass. MVP is not full release.

### S3 — interviews, assessment, offers, documents (Alpha)
- [ ] BE-013 P0: individual/panel interviews, schedule/slotted booking, participation, confirmations, cancellations/no-show, question plan, criteria allocation, reminders. DB enforces single active booking and conflict detection. FR05.
- [ ] BE-014 P0: interview evaluations drafts, mandatory score/comment, independent visibility before round closed, missing evaluations block close unless documented override, final decision/argumentation. FR05/06.
- [ ] BE-015 P0: assessment types (questionnaire/test/case/practical task), templates, assigned/submitted/reviewed/expired, scoring scale, due dates, comparison with missing values separate. Never auto-reject based on score. FR06.
- [ ] BE-016 P0: offers templates, salary conditions/date, submit/approve/reject/send, immutable sent revisions, acceptance/decline reasons, expiry, idempotent answer and onboarding creation. FR08/09.
- [ ] BE-017 P0: private upload/download, size/content checks, scan quarantine, ACL by document owner/purpose, controlled signed URL/stream, audit and deletion policy. FR03/09/12.
- Gate: complete E2E through accepted/declined offer; concurrency integration tests for booking/offer, isolation of independent scores, forbidden file download.

### S4 — product completion (Beta)
- [ ] BE-018 P1: communication templates, personalization safe escaping, candidate-visible messages/replies, internal comments/mentions, deliveries/status/next action, timeline. In-app delivery genuine; email adapter with dev sink and real configured mode. FR07.
- [ ] BE-019 P1: onboarding checklist templates, owners, readiness, documents, date/contacts, started/noShow reason, handoff; optional probation feedback with permission. FR09/10.
- [ ] BE-020 P1: analytics endpoints and export, scope filters, time metrics, conversion, source cost, recruiter workload/feedback, acceptance reasons, quality, reserve. FR10/15/16.
- [ ] BE-021 P1: notification preferences, event dedup, deadlines/overdue/summaries, jobs durable, inbox unread/read, device lifecycle, FCM adapter; no PII in push. FR11.
- [ ] BE-022 P1: admin template management/versioning, access and audit view, retention rules, privacy requests/export/delete workflow (anonymize required historical facts as policy dictates), session and security events, sensitive field minimization. FR12/15.
- [ ] BE-023 P1: integration config & outbound webhooks, signing/retry/replay protection, per-tenant secret storage, destination allowlist/no SSRF (block private metadata, redirects), sample inbound scoped endpoint if needed; record in OpenAPI. Localization fields and tenant-local workflow/aggregate reporting. FR13/15.
- [ ] BE-024 P1: Redis caching for approved public lists/aggregates with tenant+permissions+filter keys where needed, invalidation on mutation, bounded TTL, DB fallback, never cache tokens/private docs. FR13/15.
- [ ] BE-025 P2: SignalR event hub, policy groups, reconnect authorization, event dedup, REST as truth; server-sent events optional alternative only via ADR. FR11/13.
- Gate: every FR01–16 has implementation/acceptance evidence or explicitly BLOCKED; no mock successes.

### S5 — hardening, operations, final release
- [ ] BE-026 P0: threat model, resource authorization tests on each route, secret rotation, HTTPS, CORS deny-by-default (allowlist for future web), validation, request limits, account abuse controls, PII redaction, dependency audit, negative tests. FR12.
- [ ] BE-027 P0: OpenTelemetry request/db/job traces, structured correlation IDs, health dependency checks, metrics latency/error/queue age; runbook alerts and incident response. FR13.
- [ ] BE-028 P0: k6 baseline and query profiling on fixed synthetic dataset (e.g. 2 tenants, 10k candidates/1k vacancies); proposed target p95 GET ≤500ms, 50 concurrent VUs for 5min, error <1% excluding expected 4xx; report hardware/config, actual results, bottlenecks, no fabricated numbers. FR13/15.
- [ ] BE-029 P0: non-root container, compose API/worker/db/redis/storage/scanner, DB migrations as deployment step, backup/restore script for DB+file objects, restore smoke test, CI build/tests/OpenAPI diff/image scan; tag release only after passing. FR12/13.
- [ ] BE-030 P0: README, docs and full traceability, exported OpenAPI, real demo endpoint, integration test with Android build, final QA report E2E01–06. FR01–16.

## 4. Security, resilience and rules of operation
Use `PasswordHasher` via Identity; no plain passwords/token logs. Validate issuer/audience/signature/expiry, short access lifetime (proposed 10–15 min), refresh expiration (proposed 30 days), session revocation check for all sensitive requests (prefer all authenticated); rotating token transaction with reuse detection; concurrency policy compatible with client's single-flight. Prevent username enumeration, brute force, mass assignment, IDOR, SQL injection, cross-tenant object refs. Explicit allowlist of user-writable fields. Tenant resolver from trusted auth context, explicit tenant filters + defense in depth, no `IgnoreQueryFilters` without narrow audited system job; integration tests on raw SQL/exports/jobs/cache. Require CSRF only for cookie-based surfaces, bearer API no cookies. PII encryption in transit/at rest with documented operational key management. Do not expose stack trace, compensation/medical/etc unrelated data. Audit actor/context/action/entity/time/result/traceId and safe changes, no secrets or raw resumes; append-only application policy and restricted DB permissions. Consent version/purpose/time; retention duration configured and approved, no made-up legal claims. Use data minimization and dummy dataset for demo.

HttpClientFactory + timeout, bounded retry of safe requests, circuit breaker, cancellation and disposal; no retry of unsafe POST unless idempotency. Outbox retries, dead letter, no claim of exactly-once delivery across network; consumer idempotency. Queue scheduling uses clock, UTC; cancellation and recovery tests. Secure file pipeline: upload quarantine, scan asynchronously, deny download unless clean, scanner unreachable = fail closed. FCM tokens tied to current session/user/device, unregister at logout; payload only event refs. Webhook signed with timestamp/ID, replay window, no secrets in logs, restrict destinations. API docs not publicly exposed in production unless allowed.

## 5. Analytics definitions (project decisions; document precisely)
Cohort by application createdAt in requested period; stage reach counted once per application using history, including configured canonical mapping; conversion numerator unique reached next / unique reached prior, zero denominator = null. Time-to-contact/interview/offer = first qualifying event minus application createdAt, time-to-close vacancy = closedAt minus publishedAt (exclude reopened semantics or report clearly), show median and count. Acceptance = accepted / (accepted+declined) for resolved offers, expiry separately; count current final revision only. Source costs = configured attributed cost / relevant leads or hires, show missing cost as null. Recruiter workload = assigned active apps, response time = submitted feedback timestamp minus interview completion/request time per documented rule. Quality = recorded probation outcomes only; no data → null, no automatic decision. Reserve dynamics from entries/exits. UTC query windows, role/tenant isolation, tests with known fixtures. Document assumptions and denominator in API metadata and UI.

## 6. Backend matrix — 30 компетенций (адаптация исходного TypeScript-скриншота)
Все строки кроме 24 обязательны по исходной матрице; статусы первоначально TODO. Колонки evidence/first review/retest/result заполнять после исполнения, не проставлять автоматически. Официальное соответствие курсу C# подтверждает преподаватель.

| № | Исходный навык | C#/.NET доказательство |
|---:|---|---|
| 1 | Среда и инструменты | .NET CLI, SDK, IDE, restore/build/run, docker compose |
| 2 | Git и качество кода | PR, .editorconfig, dotnet format, CI, analyzers |
| 3 | Типы и strict mode | nullable refs, value/reference types, enums, warnings, compile tests |
| 4 | Функции, generics, utility types | generic result/paging, records, LINQ, delegates, extension methods, constraints |
| 5 | Объекты и доменное моделирование | entities/value objects, state invariants, domain unit tests |
| 6 | Event loop и асинхронность | отличие CLR thread pool/Task от JS event loop, async I/O, cancellation, no sync-over-async |
| 7 | Ошибки и ресурсы | exception middleware, using/await using, IDisposable, timeout tests |
| 8 | HTTP и REST | status codes, REST, pagination, idempotency, integration tests |
| 9 | Framework и routing | ASP.NET Controllers, endpoint routing, model binding |
| 10 | Middleware, hooks, ошибки | middleware, filters, exception handler, correlation |
| 11 | Runtime validation | DTO validation + domain invariants, invalid payload tests |
| 12 | Configuration, secrets | Options validate on start, env/user-secrets, no secret commits |
| 13 | Modules, DI | Clean Architecture, lifetimes, dependency/architecture tests |
| 14 | SQL и моделирование | ERD, keys/indexes, SQL queries and explain |
| 15 | ORM, migrations | EF Core, versioned migrations, migration smoke test |
| 16 | Транзакции, конкурентность | row version, unique constraints, atomic outbox, race tests |
| 17 | Аутентификация | Identity, JWT, refresh rotation/revoke |
| 18 | Авторизация | RBAC, policies, tenant and object-level denial tests |
| 19 | Защита API | rate limit, mass assignment, validation, PII redaction |
| 20 | HTTP clients и устойчивость | HttpClientFactory, retries/timeouts/breaker, failure tests |
| 21 | Очереди, фоновые задачи | durable outbox/worker, retry/dead letter, restart recovery |
| 22 | Кэширование | Redis keys/TTL/invalidation/fallback, test isolation |
| 23 | OpenAPI, совместимость | schema JSON, DTO contract checks, v1 versioning, diff CI |
| 24 | WebSocket/SSE (рекомендуется) | SignalR hub + auth/reconnect tests, explain transport |
| 25 | Unit tests | xUnit domain/use-case tests |
| 26 | Integration и API tests | WebApplicationFactory, PostgreSQL Testcontainers, negative access |
| 27 | Логи, метрики, трассировка | OTel + ILogger + correlation, trace evidence |
| 28 | Профилирование, нагрузка | k6 actual run and EXPLAIN baseline, p95 report |
| 29 | Docker, CI/CD, эксплуатация | Docker Compose, CI, backup/restore, runbook |
| 30 | Итоговый сервис | deployed API, 5-role E2E with Android, demo documentation |

## 7. Тестовая стратегия и команды
Unit: transitions, eligibility, offer/version, scoring, analytics, permission decisions, validators, retries. Integration: actual PostgreSQL migrations, tenant isolation every resource, token rotation/replay/revoke, cache/outbox restarts, file quarantine, booking races, idempotency, state/history atomicity, schema serialization, pagination. Architecture: references/layer boundaries. Load: documented dataset and p95. Security: negative ACL for each role/object; two tenants; API tests include 401/403/404/409/413/415/429; never rely only on EF InMemory. Proposed coverage gate ≥80% for Domain/Application line coverage plus all critical branches; no fake tests to reach number.

Run in actual repository (adjust path to actual solution):
```sh
dotnet --info
dotnet restore
dotnet build -c Release --no-restore
dotnet test -c Release --no-build --logger trx
dotnet format --verify-no-changes
docker compose config
docker compose up -d
# run documented migration step, health and API contract export
# k6 run tests/load/smoke.js (after provisioning synthetic fixtures)
```
CI must execute integration tests with Docker/PostgreSQL; if no Docker available locally, mark BLOCKED and use CI result only when actually observed. Document API base URL for Android emulator and phone; do not hardcode production secrets or bypass TLS. Export machine-readable OpenAPI, examples, migration and seed scripts. Provide a test/demo token flow, no passwords in source. Add instructions for rollback/recovery; test restore to isolated environment.

## 8. Deliverables and final report
- Code + migrations + Docker/CI + API schema (versioned) + setup scripts. ER diagram and architecture diagram, authorization policy matrix, endpoint inventory, error codes, metrics definitions, security/runbook, ADRs.
- `docs/requirements-traceability.md`: FR ID | tasks | endpoints | tests | commit | status | blocker. `docs/backend-matrix.md`: all 30, evidence, review and retest status. `docs/test-reports/`: real outputs, failures and corrections. `docs/progress.md`: next task and integration contract version.
- Final response: completed and incomplete tasks, actual test counts/coverage, endpoints tested, Docker/deployment status, sample setup commands, known security/operational limitations, next steps. Release only if common DoD and required gates passed. Do not claim all requirements satisfied if external credentials, actual device integration, load or recovery checks are missing.

## 9. First execution prompt
«Прочитай этот файл и docs/SHARED_CONTRACT.md. Проверь текущий репозиторий. Создай AGENTS.md, backlog, матрицу компетенций и traceability. Начни S0, затем реализуй S1 по задачам BE-001–008, тестируя каждый срез. Экспортируй OpenAPI и сообщи точный путь Android-команде. Не меняй общий контракт без ADR. После gate S1 продолжай S2–S5 по плану; если ограничен текущей сессией, фиксируй реальное состояние и следующий ID, не объявляй работу завершённой.»

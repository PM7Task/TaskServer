# SmartHire — общий контракт для двух Codex
Версия плана 1.0 | 03.12.2026 | Статус: проект требований, не реализован.

Этот файл положить в оба репозитория как `docs/SHARED_CONTRACT.md`. Планы 01 и 02 ссылаются на него. Backend владеет машинным OpenAPI (`docs/openapi.json`); Android принимает ровно ту же версию. Изменения контракта фиксировать ADR и согласовывать между репозиториями; не придумывать несовместимые маршруты или enum. Ни один из этих файлов не является готовым исполняемым API.

## 1. Источники и границы
- Основной источник: «SmartHire | Концепция продукта», 11 страниц (переданный PDF). Разделы 1–19 — продуктовые требования. Матрица на скриншоте — 30 навыков TypeScript Backend, из них 29 обязательных и WebSocket/SSE рекомендуемый. Переносим смысл в C#/.NET, но не выдаём его за формальное прохождение TypeScript. Android-матрица разработана дополнительно; официальную программу колледжа нужно сверить отдельно.
- Пользователь утвердил направление Kotlin/Jetpack Compose + ASP.NET Core API. PostgreSQL, .NET 10 LTS, границы релизов, технологии, правила и численные пороги ниже — предлагаемые инженерные решения, подлежащие уточнению владельцем проекта. Не подменять требования PDF упрощённым CRUD. Веб-клиент не входит в эту поставку, но API должен оставаться пригодным для него (разделы 16–17).
- Цель: единая B2B-система от потребности в найме до выхода и адаптации. В учебном выпуске применять только синтетические персональные данные. Не заявлять правовое соответствие, промышленную готовность или подтверждённые бизнес-эффекты без отдельной проверки.

## 2. Реестр требований (идентификаторы использовать в backlog, тестах и отчёте)
| ID | Раздел PDF | Требование и результат проверки |
|---|---|---|
| FR01 | 1–4 | Единая система, пять ролей, рабочие пространства и история; сквозной сценарий с 5 аккаунтами |
| FR02 | 5 | Вакансия: шаблон/потребность, критерии, ответственные, согласование и сроки, публикации/источники, пауза, повторное открытие, закрытие, архив; тест переходов |
| FR03 | 6 | Единый профиль, контакты, резюме, источник, навыки, опыт, поиск, фильтры, подборки, теги, резерв, возможные дубликаты и безопасное объединение, согласия/хранение, перенос между вакансиями с историей; проверка доступа и объединения |
| FR04 | 7 | Настраиваемая воронка с каноническими этапами, SLA, ответственными, хронологией и сопоставимой аналитикой |
| FR05 | 8 | Индивидуальное/панельное интервью, слоты, подтверждения, вопросы, распределение критериев, независимые оценки до завершения обсуждения, полнота, финальное решение |
| FR06 | 9 | Анкеты, тесты, кейсы, практические задания, шаблоны, шкалы, комментарии, сроки, сравнение по критериям и защита результатов |
| FR07 | 10 | Шаблоны сообщений, персонализация, внутренние комментарии/упоминания, доставка/ответ/следующее действие, история коммуникаций |
| FR08 | 11 | Шаблон оффера, компенсация, условия, дата, согласование, версии, отправка, принятие/отказ и причины |
| FR09 | 12 | Сбор сведений и документов, дата выхода и контакты, задачи адаптации, ответственные и готовность, факт выхода/невыхода и причина |
| FR10 | 13 | Время до контакта/интервью/оффера/закрытия, конверсия и причины, каналы и стоимость, нагрузка, скорость обратной связи, принятые офферы, качество после испытания при наличии данных, резерв; срезы по организации/подразделению/вакансии/источнику/периоду |
| FR11 | 14 | Релевантные уведомления: отклики, сроки и интервью, просрочки, статусы, документы и адаптация, сводки, настройки |
| FR12 | 15 | Минимальные права по ролям/подразделениям/объектам, защита полей/файлов, аудит, сроки хранения/согласия/удаление, сессии/подозрительная активность, резервирование и восстановление |
| FR13 | 16 | Серверная бизнес-логика, целостность, маршрутизация, события, отчёты, интеграционные интерфейсы, доступность |
| FR14 | 17 | Мобильный доступ к приоритетным задачам, вакансиям/кандидатам, интервью, оценкам, решениям/офферам, уведомлениям и кабинету кандидата |
| FR15 | 18 | Организации, юрлица, подразделения, бренды/регионы, изоляция, собственные шаблоны/процессы, пакетные операции, локальные и общие отчёты, локализация, обратная совместимость |
| FR16 | 19 | Расширяемость, кадровый резерв и накопление данных; аналитика не принимает решения автоматически |

## 3. Роли и правила доступа
Идентификаторы enum: `candidate`, `hr`, `hiringManager`, `interviewer`, `admin`. Кандидат регистрирует собственный аккаунт; сотрудники получают приглашение или создаются администратором. Нельзя выбирать служебную роль при публичной регистрации. Роль — членство в конкретной организации и при необходимости подразделении; пользователь может иметь несколько членств. Один активный контекст на сессию, переключение выдаёт новый контекст/token. Публичные вакансии доступны кандидату независимо от его членства; его отклик привязан к организации вакансии. Кандидат видит только свои данные и разрешённые публичные поля, никогда внутренние комментарии или оценки.

| Возможность | candidate | hr | hiringManager | interviewer | admin |
|---|---|---|---|---|---|
| Публичные вакансии, свой профиль | да | свой профиль | свой профиль | свой профиль | свой профиль |
| Отклик/отзыв, подтверждение слота, ответ на оффер | свои | нет | нет | нет | нет |
| Вакансии, кандидаты, воронка | свои статусы | назначенная область | назначенные вакансии/shortlist | только назначенный контекст интервью | настройки и разрешённые метаданные |
| Согласование вакансии/финальное решение/оффер | нет | подготовка и отправка после согласования | назначенные согласования | нет | только при отдельном полномочии |
| Интервью | своё расписание | планирование | назначенные | назначенные, собственная оценка | служебные метаданные |
| Оценки | свои задания, без внутренних баллов | разрешённые после закрытия | разрешённые после закрытия | свои до закрытия | нет по умолчанию |
| Аналитика | нет | своя область | своя область | нет | агрегаты при отдельном праве |
| Пользователи/роли/настройки/аудит | нет | нет | нет | нет | своя организация, аудит без лишних PII |

Дополнительные permissions фиксируются в `docs/permissions.md`. Политики проверяют роль + tenant + подразделение + назначение/владение + состояние объекта. Администратор не получает доступ ко всем резюме/компенсациям автоматически. HR не может согласовать собственный оффер вместо руководителя. В URL идентификаторы не являются разрешением. На чужой tenant/object, наличие которого нельзя раскрывать, возвращать 404; при известном доступном объекте без права действия — 403.

## 4. Модель состояний
- Vacancy: `draft → pendingApproval → approved → published ↔ paused → closed → archived`; отклонение согласования возвращает в draft с причиной. Повторное открытие closed требует нового согласования или разрешённого правила и аудита. Archived — только чтение.
- Application: канонические этапы `new`, `screening`, `interview`, `assessment`, `finalDecision`, `offer`, `hired`; терминальные выходы `rejected`, `withdrawn`. UI-этапы настраиваются с привязкой к каноническому этапу (для отчётов). Пропуск/возврат только по явно настроенному переходу и с причиной, история неизменяема. `hired` означает подтверждённый фактический выход, не принятие оффера. Принятие оффера создаёт onboarding.
- Interview: `scheduled`, `confirmed`, `completed`, `cancelled`, `noShow`. Слот свободен/занят/отменён; одна активная бронь на слот. Время UTC, UI локализует.
- Assessment: `assigned`, `submitted`, `reviewed`, `expired`, `cancelled`. Оценки интервью: `draft`, `submitted`, `locked`. Независимые оценки скрыты от других до закрытия раунда; корректировки после блокировки — новая ревизия с аудитом.
- Offer: `draft`, `pendingApproval`, `approved`, `sent`, `accepted`, `declined`, `expired`, `withdrawn`. Условия после отправки неизменяемы; изменение создаёт новую версию с повторным согласованием. Только текущий sent доступен для ответа. Повторное принятие не создаёт вторую адаптацию.
- Onboarding: `planned`, `inProgress`, `ready`, `started`, `noShow`, `cancelled`; `started` переводит отклик в hired в одной транзакции. При noShow обязательна причина, дальнейший переход определяется политикой.

## 5. REST API: план маршрутов v1
Префикс `/api/v1`; ниже все пути относительно него. Внешние интеграции используют отдельные credentials/scopes. Зафиксировать точные request/response DTO каждого маршрута в OpenAPI до реализации связанного Android-экрана; таблица задаёт обязательную семантику, не заменяет OpenAPI. Методы в одной строке могут обозначать несколько отдельных endpoint.

| Область | Маршруты | Действия |
|---|---|---|
| Auth | POST `/auth/register`, `/auth/login`, `/auth/refresh`, `/auth/logout`, `/auth/logout-all`, `/auth/switch-context`, `/auth/accept-invitation`, `/auth/forgot-password`, `/auth/reset-password`; GET `/auth/sessions`; DELETE `/auth/sessions/{id}` | регистрация кандидата, токены, приглашение, восстановление, отзыв сессии |
| Me | GET/PATCH `/me`; GET `/me/memberships`; GET/PATCH `/me/preferences`; POST `/me/consents`; GET `/me/consents`; POST `/me/privacy-requests` | профиль, локаль/уведомления, согласия, запрос выгрузки/удаления |
| Organizations | GET/POST `/organizations`; GET/PATCH `/organizations/{id}`; GET/POST `/organizations/{id}/departments`, `/legal-entities`, `/brands`, `/regions` (с тем же префиксом); PATCH соответствующего элемента; GET/POST `/organizations/{id}/memberships`; PATCH/DELETE membership по id; POST `/organizations/{id}/invitations` | управление организационной структурой, членствами; создание организации только provisioning-админом с отдельным правом |
| Vacancies | GET `/public/vacancies`, `/public/vacancies/{id}`; GET/POST `/vacancies`; GET/PATCH `/vacancies/{id}`; POST `/vacancies/{id}/submit`, `/approve`, `/reject-approval`, `/publish`, `/pause`, `/reopen`, `/close`, `/archive`; GET/POST `/vacancies/{id}/publications`; PATCH publication по id | публичный каталог и внутреннее управление |
| Candidates | GET/POST `/candidates`; GET/PATCH `/candidates/{id}`; GET `/candidates/{id}/timeline`; POST `/candidates/{id}/tags`, `/reserve`; DELETE tag/reserve; GET `/candidates/duplicates`; POST `/candidates/merge`; GET/POST `/candidate-segments`; GET `/candidate-segments/{id}/candidates`; PATCH/DELETE segment | HR-профили, резерв, дубликаты, подборки |
| Applications | POST `/applications`; GET `/me/applications`; GET `/applications`, `/applications/{id}`, `/applications/{id}/timeline`; POST `/applications/{id}/transition`, `/withdraw`, `/transfer`; POST `/applications/bulk-transition` | отклики, изменение этапа, перенос создаёт связанную запись, старую историю сохраняет; bulk даёт поэлементный результат |
| Templates | GET/POST `/templates/{kind}`; GET/PATCH/DELETE `/templates/{kind}/{id}`; GET/PATCH `/vacancies/{id}/pipeline` | kind: vacancy, pipeline, interview, assessment, message, offer, onboarding; версионирование и привязка к организации |
| Interviews | GET/POST `/interviews`; GET/PATCH `/interviews/{id}`; GET/POST `/interviews/{id}/slots`; POST `/interviews/{id}/book`, `/confirm`, `/cancel`, `/complete`; GET `/interviews/{id}/evaluations`; POST `/interviews/{id}/evaluations`; PATCH `/interviews/{id}/evaluations/{evaluationId}`; POST `/interviews/{id}/evaluations/{evaluationId}/submit`; POST `/interviews/{id}/close-evaluation-round` | расписание, слоты, оценка, закрытие раунда |
| Assessments | GET/POST `/assessments`; GET `/assessments/{id}`; POST `/assessments/{id}/submit`, `/review`, `/cancel`; GET `/vacancies/{id}/candidate-comparison` | задания, ответы, оценка, сравнение |
| Communication | GET/POST `/applications/{id}/messages`; GET/POST `/applications/{id}/comments`; POST `/messages/{id}/reply`; POST `/messages/{id}/follow-up`; GET `/messages/{id}/delivery` | внешние/внутренние сообщения разделены, шаблоны, упоминания, ответ, статус, следующая задача |
| Offers | GET/POST `/offers`; GET/PATCH `/offers/{id}`; POST `/offers/{id}/submit`, `/approve`, `/reject-approval`, `/send`, `/revise`, `/respond`, `/withdraw`; GET `/offers/{id}/versions` | согласование, версия, доставка, ответ |
| Documents | POST `/documents` (multipart); GET `/documents/{id}`, `/documents/{id}/download`; DELETE `/documents/{id}` | приватный файл, metadata, проверка владения и сканирования |
| Onboarding | GET `/onboardings`, `/onboardings/{id}`; PATCH `/onboardings/{id}`; GET/POST `/onboardings/{id}/tasks`; PATCH `/onboardings/{id}/tasks/{taskId}`; POST `/onboardings/{id}/start`, `/no-show` | выход, чек-лист, готовность и причины |
| Analytics | GET `/analytics/overview`, `/funnel`, `/sources`, `/recruiters`, `/offers`, `/quality`, `/reserve` (с префиксом `/analytics`); GET `/analytics/export` | фильтры, определения метрик, экспорт по правам |
| Notifications | GET `/notifications`; POST `/notifications/{id}/read`, `/notifications/read-all`; POST/DELETE `/devices` (DELETE по id) | inbox, FCM token registration/revoke |
| Admin | GET `/audit-logs`, `/security-events`, `/privacy-requests`; POST `/privacy-requests/{id}/resolve`; GET/PATCH `/retention-policies`; GET/POST `/integrations`; PATCH/DELETE `/integrations/{id}`; GET `/integrations/{id}/deliveries`; POST `/integrations/{id}/deliveries/{deliveryId}/retry` | аудит, политики, приватность, webhooks и статус доставки |
| System | GET `/health/live`, `/health/ready` вне API-префикса; GET `/openapi/v1.json` (или документированный эквивалент) | health, контракт |

Уточнение: пути с перечислением нескольких ресурсов разворачивать в полные маршруты под указанным родительским префиксом. Добавить GET `/me/tasks`, `/me/interviews`, `/me/offers`, `/me/assessments`, `/me/onboarding` для безопасного кандидатского представления; POST `/me/documents` можно не дублировать, использовать `/documents` с ownership. Дополнительные явные действия: POST `/applications/{id}/decision` (назначенный manager, аргументация и версия), `/interviews/{id}/reschedule`, `/interviews/{id}/no-show` (уполномоченный staff), `/me/consents/{id}/revoke` (история сохраняется), `/onboardings/{id}/probation-feedback` (уполномоченный staff); GET `/me/messages` и `/me/documents` (только свои разрешённые записи). После approve вакансия имеет статус approved, publish — отдельное действие HR. Для создания/назначения/редактирования vacancy требуется проверка tenant и полномочий; состояние approved при изменении критичных условий возвращается на согласование. Не возвращать EF entities и внутренние поля. GET списков предусматривает page, pageSize (default 20, max 100), search, sort whitelist, применимые фильтры. Для аналитики диапазон `from` inclusive, `to` exclusive, UTC, tenant scope.

## 6. Wire format, DTO и ошибки
- JSON camelCase, идентификатор UUID string, enum lowerCamelCase, дата UTC ISO 8601, дата без времени `YYYY-MM-DD`; денежные суммы — integer minor units + ISO currency (для KZT 100 minor units = 1 ₸). Никаких float для денег. Поля nullable явно отмечать в схеме. Контракт дат, сортировки и enum тестировать на обеих сторонах.
- Access token JWT с `sub`, `sid`, `jti`, `exp`, `iss`, `aud`, активным контекстом и серверно проверяемыми правами. Refresh token opaque, одноразовая ротация, хранить hash на сервере. Auth response: `accessToken`, `refreshToken`, `expiresIn`, `user` (id, displayName), `context` (organizationId nullable, membershipId nullable, role, permissions[]). `/me` возвращает контекст и допустимые действия. Android отправляет `Authorization: Bearer …`. Контекст берётся из проверенной сессии, а не произвольного заголовка клиента.
- List: `{items:[], page:1, pageSize:20, total:0}`. Мутации возвращают актуальный объект/статус; создание 201, чтение 200, удаление/действие без тела 204. Критичные редактирования/переходы передают `version` (int, concurrency token); устаревшая версия 409 `version_conflict`.
- Ошибки `application/problem+json`: `type`, `title`, `status`, `detail` (без PII), `instance`, `code`, `traceId`, `errors` (map field → string[] для validation). 400 invalid input, 401 unauthenticated/expired, 403 forbidden, 404 not found, 409 conflict/invalid transition/slot taken/duplicate application, 413 file too large, 415 invalid media, 429 rate limited (+ Retry-After), 500/503 generic. Android не анализирует текст detail для логики; использует code/status.
- `Idempotency-Key` UUID для отклика, бронирования, ответа на оффер, bulk transition и создания оффера; scope user+tenant+route, same key/same payload returns prior result, different payload 409; хранить результат ограниченное время (проектный default 24h). Не ретраить мутации без ключа.
- Core DTO минимум: `VacancySummary(id,title,companyName,location,employmentType,salaryMinMinor?,salaryMaxMinor?,currency?,status,version,updatedAt)`; detail добавляет description, requirements, responsibilities, criteria, public fields / staff-only ownerIds и approvals по политике. `Application(id,vacancyId,candidateId?,stageId,canonicalStage,statusReason?,version,createdAt,updatedAt,allowedActions[])`; candidate response omits other IDs/PII. `Interview(id,applicationId,startAt?,endAt?,status,mode,locationOrJoinUrl?,version,allowedActions[])`; `Slot(id,startAt,endAt,available,version)`; `Evaluation(id,interviewId,criteriaScores[],comment,status,version)`; `Offer(id,applicationId,version,revision,status,compensationMinor,currency,conditions,startDate,expiresAt?,allowedActions[])`; `Notification(id,type,title,body,entityType,entityId?,createdAt,readAt?)`. Для внутренних, публичных и кандидатских ответов использовать отдельные DTO/схемы, не маскировать лишнее только на клиенте.
- Документы: `multipart/form-data` file + purpose + owner reference; default PDF/DOCX/JPEG/PNG max 10 MiB, magic bytes + allowlist + quarantine + malware scanner; metadata `id,fileName,mediaType,size,scanStatus,createdAt`, скачивание только после clean и проверки прав; signed URL short-lived либо защищённый streaming; не передавать постоянный публичный URL.
- Realtime: SignalR hub `/hubs/events`, событие `entityChanged {eventId,entityType,entityId,occurredAt}` без чувствительных полей, серверные группы по разрешённому контексту; повторная авторизация при reconnect; Android обновляет REST по событию. Если SignalR отсутствует на этапе MVP — refresh/polling, не отмечать рекомендуемый навык выполненным. FCM payload содержит eventId/type/entityId без PII, локальная навигация проверяет доступ. В dev — реальная in-app inbox + dev delivery sink; реальная доставка FCM/email требует внешней конфигурации и доказательства.

## 7. Границы версий и общая последовательность
| Этап | Сервер | Android | Контроль |
|---|---|---|---|
| S0 | ADR, схемы, OpenAPI skeleton | wireframes, Gradle, DTO/contract fixtures | общий контракт утверждён |
| S1 | Auth, tenant, vacancy, profile | login, навигация, роли, вакансии | реальные запросы |
| S2 MVP | applications, pipeline, история | отклики, HR pipeline, manager approval | сценарий до интервью |
| S3 Alpha | interviews, assessment, offers, docs | расписание, оценки, офферы, файлы | сквозной сценарий 5 ролей |
| S4 Beta | communication, onboarding, analytics, notification, admin | все функциональные модули | FR01–FR16 прослеживаются |
| S5 Release | security, load, recovery, deployment, integrations | accessibility, device tests, release APK | совместная приёмка |
Сроки определяются после инвентаризации репозиториев. Не считать MVP готовым полным продуктом. Если блокер внешнего сервиса, показать статус BLOCKED и dev adapter отдельно, а не симулировать успех в production.

## 8. Общий Definition of Done и сквозные проверки
- E2E01: admin создаёт подразделение/приглашает HR, manager, interviewer; кандидат регистрируется; HR создаёт вакансию, manager утверждает, HR публикует; кандидат откликается; HR скрининг/интервью; кандидат бронирует слот; interviewer с собственной оценкой; manager решает, HR оформляет и после согласования отправляет оффер; кандидат принимает; onboarding checklist; выход → hired; уведомления, аудит, аналитика согласованы.
- E2E02: пользователь другой организации пытается читать/изменять все основные ресурсы по известному ID — отказ без утечки. Кандидат не видит оценки/комментарии, интервьюер не видит компенсацию, админ без permission не видит PII.
- E2E03: двойной отклик/двойная бронь/двойное принятие/конкурирующее изменение — не создают дублей; старая версия 409 и UI refresh. Отказ от оффера, отзыв отклика, отмена интервью, noShow и причины проверены.
- E2E04: истекший access обновляется один раз, invalid/reused refresh отзывает сессию; logout/revoke очищает клиент; offline, timeout, 429, 500 показывают корректное состояние; повторная мутация только идемпотентная.
- E2E05: загрузка допустимого файла, блокировка неподходящего/инфицированного, запрет чужого скачивания; согласие и запрос удаления, аудит и retention.
- E2E06: расчёт аналитики на фиксированных fixtures, воронка с кастомными этапами, дедлайны, push/deep link, внешняя доставка при наличии credentials, восстановление из резервной копии.
- Приёмка: каждый FR/навык имеет ссылку на commit/file/test и наблюдаемый результат. Статусы TODO/IN_PROGRESS/PASS/FAIL/BLOCKED/NOT_APPLICABLE (только с основанием и согласованием). Не выдумывать прогоны. Для релиза нужны реальные сборки и интеграция; утверждение «все требования выполнены» только после всех обязательных PASS и согласованных исключений.

## 9. Документы к защите
README с запуском Windows/Linux и Android emulator/physical device, architecture/ADR, ER diagram, use cases, permissions, API schema, requirements traceability, две матрицы навыков, тест-план/отчёт, performance/security report, runbook backup/restore, руководство пользователя по 5 ролям, APK + commit/tag, сценарий демонстрации и синтетические demo accounts (пароли через env, не в production). Источники для проверки выбранных технологий: https://dotnet.microsoft.com/en-us/platform/support/policy ; https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/overview?view=aspnetcore-10.0 ; https://developer.android.com/topic/architecture/recommendations ; https://developer.android.com/develop/ui/compose/bom .

# SmartHire Android Handoff

## Подключение

| Окружение | Base URL клиента | Порт |
|---|---|---:|
| Android Emulator, API на компьютере | `http://10.0.2.2:5080/api/v1` | 5080 |
| Терминал или браузер на компьютере | `http://127.0.0.1:5080/api/v1` | 5080 |
| Физический телефон по USB с `adb reverse tcp:5080 tcp:5080` | `http://127.0.0.1:5080/api/v1` | 5080 |

Порт 5080 используется в примерах и в Compose по умолчанию. Меняя порт, обновите Base URL клиента и обе стороны `adb reverse`. Для SDK на компьютере `/health/live` проверяет процесс, а `/health/ready` — связь с PostgreSQL и миграции.

OpenAPI работает по `http://127.0.0.1:5080/openapi/v1.json`, Swagger UI — по `http://127.0.0.1:5080/swagger/index.html`. Оба маршрута доступны в `Development`. В репозитории [схема опубликованных операций](openapi.json) и [инвентарь планируемых маршрутов](openapi-planned.json). Интеграция должна опираться на опубликованные DTO.

HTTP предназначен для локального отладочного подключения. Для Android разрешайте cleartext только в отладочной сборке с локальной конфигурацией. Публичная среда и её HTTPS Base URL пока не предоставлены.

## Аутентификация и аккаунт

Пути в таблице относительны к `/api/v1`. POST-запросы с JSON передаются с `Content-Type: application/json`. Для защищённых операций передавайте `Authorization: Bearer <accessToken>`.

| Метод и путь | Доступ | Запрос | Успешный ответ |
|---|---|---|---|
| POST `/auth/register` | Публичный | `{email,password,displayName}` | 201, `AuthResponse`. Создаёт кандидата |
| POST `/auth/login` | Публичный | `{email,password,membershipId?}` | 200, `AuthResponse` |
| POST `/auth/refresh` | Публичный с refresh token | `{refreshToken}` | 200, `AuthResponse` с новой парой |
| POST `/auth/switch-context` | Bearer | `{membershipId}`, UUID или null | 200, `AuthResponse` |
| POST `/auth/logout` | Bearer | Без тела | 204 |
| POST `/auth/logout-all` | Bearer | Без тела | 204 |
| GET `/auth/sessions` | Bearer | `page`, `pageSize` | 200, пагинированные сессии |
| DELETE `/auth/sessions/{id}` | Bearer | UUID своей сессии | 204 |
| POST `/organizations/{id}/invitations` | Admin активной организации | `{email,role}` | 201, `{id,role,expiresAt}` |
| POST `/auth/accept-invitation` | Публичный с одноразовым токеном | `{token,password,displayName}` | 200, `AuthResponse` с контекстом приглашения |
| POST `/auth/forgot-password` | Публичный | `{email}` | 204 при настроенной доставке для известного и неизвестного адреса |
| POST `/auth/reset-password` | Публичный с одноразовым токеном | `{token,newPassword}` | 204, прежние сессии отозваны |
| GET `/me` | Bearer | Без тела | 200, `MyAccount` |
| PATCH `/me` | Bearer | `{displayName?,candidateProfile?}`. В кандидатском блоке `{phone,resumeTitle}` | 200, `MyAccount` |
| GET `/me/consents` | Bearer | `page`, `pageSize` | 200, пагинированная история согласий |
| POST `/me/consents` | Bearer | `{purpose,policyVersion}` | 201, согласие. Повтор активного согласия возвращает 200 |
| POST `/me/consents/{id}/revoke` | Bearer | Без тела | 204, история сохраняется |
| GET `/me/preferences` | Bearer | Без тела | 200, `{locale,timeZone,pushEnabled,emailEnabled}` |
| PATCH `/me/preferences` | Bearer | Любое непустое подмножество полей настроек | 200, обновлённые настройки |
| GET `/me/memberships` | Bearer | `page`, `pageSize` | 200, членства текущего пользователя |
| GET `/public/vacancies` | Публичный | `page`, `pageSize`, `search?`, `location?`, `employmentType?`, `organizationId?`, `sort?` | 200, опубликованные вакансии |
| GET `/public/vacancies/{id}` | Публичный | UUID вакансии | 200, карточка опубликованной вакансии или 404 |
| GET `/organizations`, GET `/organizations/{id}` | Активный служебный контекст | Для списка `page`, `pageSize` | 200, активная организация |
| PATCH `/organizations/{id}` | Admin активной организации | `{name,version}` | 200, новая версия организации |
| GET `/organizations/{id}/departments` | Активный служебный контекст | `page`, `pageSize` | 200, список подразделений |
| POST `/organizations/{id}/departments` | Admin активной организации | `{name,parentId}`, `parentId` nullable | 201, созданное подразделение |
| PATCH `/organizations/{id}/departments/{departmentId}` | Admin активной организации | `{name,parentId,version}` | 200, актуальное подразделение |
| GET `/organizations/{id}/memberships` | Admin активной организации | `page`, `pageSize` | 200, список `{id,userId,displayName,role}` |
| POST `/organizations` | Администратор с полномочием provisioning | `{name}` | 201, организация и отдельное членство создателя |
| POST `/organizations/{id}/memberships` | Admin активной организации | `{userId,role,departmentId?}` для уже принятого сотрудника | 201, членство |
| PATCH `/organizations/{id}/memberships/{membershipId}` | Admin активной организации | `{role,departmentId,version}` | 200, актуальное членство |
| DELETE `/organizations/{id}/memberships/{membershipId}` | Admin активной организации | Без тела | 204, деактивированное членство |
| GET `/organizations/{id}/legal-entities`, `/organizations/{id}/brands`, `/organizations/{id}/regions` | Активный служебный контекст | `page`, `pageSize` | 200, пагинированный справочник |
| POST в те же справочники, PATCH элемента по его UUID | Admin активной организации | `{name,code}`, для PATCH также `version` | 201 при создании, 200 при изменении |
| GET `/security-events` | Admin активной организации | `page`, `pageSize` | 200, события безопасности своей организации |

В `AuthResponse` поля `accessToken` и `refreshToken` — строки, `expiresIn` — число секунд, `user` содержит UUID `id` и строку `displayName`, `context` имеет вид ниже. Элемент списка сессий содержит `id`, nullable `membershipId`, `createdAt`, `expiresAt` и `current`. Элемент списка членств содержит `id`, `organizationId`, `organizationName` и `role`. Списки обёрнуты в `{items,page,pageSize,total}`. Нумерация начинается с 1, стандартный размер 20, максимум 100.

Пример ответа `GET /me` для кандидата.

```json
{
  "user": {
    "id": "05dc722a-5d5c-4f7c-a68b-24858775c8cc",
    "displayName": "Demo Candidate"
  },
  "context": {
    "organizationId": null,
    "membershipId": null,
    "role": "candidate",
    "permissions": []
  },
  "allowedActions": ["session.list", "session.revoke", "session.logout", "session.logoutAll", "profile.update", "preferences.read", "preferences.update"]
}
```

Для сотрудников `role` принимает значение `hr`, `hiringManager`, `interviewer` или `admin`. Контекст содержит UUID организации и членства. `departmentId` в контексте и в списке членств может быть null. Поля `departmentId` и `version` в административном списке нужны для изменения области членства. Права и действия вычисляет сервер. Изменение или отзыв членства прекращает действие access и refresh токенов связанных с ним сессий. Проверяйте `allowedActions` при показе действий. Сервер заново проверяет полномочие при запросе.

Настройки привязаны к пользователю и сохраняются при смене организации. Поддерживаются языки `ru`, `kk`, `en` и часовые пояса IANA. Начальные значения — `ru`, `Etc/UTC`, `pushEnabled=false`, `emailEnabled=false`. PATCH сохраняет прежние значения опущенных полей. Некорректные настройки возвращают 400. Флаги управляют предпочтениями пользователя, а доставка уведомлений добавляется отдельным этапом.

В кандидатском контексте `/me` возвращает `candidateProfile` с nullable `phone`, `resumeTitle` и `resumeUpdatedAt`. При редактировании блока отправляйте оба поля `phone` и `resumeTitle`, передавая `null` для очистки. Телефон принимается в международном формате E.164, время обновления метаданных выставляет сервер. Загрузка файла и ссылка на него появятся в модуле документов. В служебном контексте `candidateProfile` равен `null`.

Элемент истории согласий содержит `id`, `purpose`, `policyVersion`, `grantedAt`, `revokedAt`. Для каждого назначения сервер принимает только настроенную актуальную версию. Если она недоступна, ответ содержит 409 `consent_policy_unavailable`. Перед отправкой согласия мобильная команда должна показывать текст утверждённой версии. Для локальной разработки используется отдельная тестовая версия из `ConsentPolicies`, например `ConsentPolicies__recruitment=v1`.

Публичный каталог ищет по названию вакансии и компании. Фильтр `location` ищет по части названия локации. Значения `employmentType` — `fullTime`, `partTime`, `contract`, `internship`, `temporary`. Поддерживаемые сортировки — `-updatedAt` по умолчанию, `updatedAt`, `title`, `-title`. Карточка содержит описание, требования, обязанности и публичные критерии. Зарплата передаётся в минимальных денежных единицах с nullable валютой. Опубликованные записи могут принадлежать разным компаниям.

### Служебные вакансии

`GET /vacancies` принимает `page`, `pageSize`, `search` по названию, `status` и `sort`. `GET /vacancies/{id}` добавляет к служебной карточке данные вакансии, даты переходов, причину отклонения, `departmentId`, `ownerIds` с UUID назначенных членств и `hiringManagerMembershipId`. В активном контексте HR или руководителя каталог показывает вакансии, на которые назначено его членство.

Для создания HR отправляет следующий объект на `POST /api/v1/vacancies`. В примере UUID нужно заменить на UUID активного членства руководителя в своей организации. Можно указать `departmentId` в области обоих членств. Если поле пропущено, используется подразделение HR при его наличии.

```json
{
  "title": "Support specialist",
  "location": "Almaty",
  "employmentType": "fullTime",
  "hiringManagerMembershipId": "00000000-0000-4000-8000-000000000001",
  "content": {
    "description": "Help customers",
    "requirements": ["Kazakh"],
    "responsibilities": ["Answer requests"],
    "criteria": ["Clear writing"]
  }
}
```

Успешное создание возвращает 201 и карточку с `version: 1`. `PATCH /vacancies/{id}` требует `version` и разрешает передать `title`, `location`, `employmentType`, `hiringManagerMembershipId` или полный блок `content`. Разрешено редактировать черновик, вакансию на согласовании, согласованную или закрытую вакансию. Изменение согласованной вакансии отправляет её на повторное согласование.

В каждый `POST /vacancies/{id}/{action}` передаётся `{ "version": 1 }` с текущим значением версии. Для `reject-approval` требуется также `reason`. HR выполняет `submit`, `publish`, `pause`, `reopen`, `close` и `archive`. Назначенный руководитель выполняет `approve` и `reject-approval`. Перед повторным открытием закрытой вакансии текущий руководитель должен быть активен. После `reopen` для закрытой вакансии нужны новые `approve` и `publish`. Сервер возвращает 409 при устаревшей версии или недопустимом переходе. Сначала запросите актуальную карточку, чтобы показать текущее состояние пользователю.

`GET /vacancies/{id}/publications?page=1&pageSize=20` возвращает активные и завершённые внешние размещения в порядке от новых к старым. Чтение доступно назначенным HR и руководителю. Для опубликованной вакансии HR регистрирует размещение через `POST` на том же пути с телом `{"source":"job-board","url":"https://example.invalid/listing","cost":{"amountMinor":2000,"currency":"KZT"}}`. Код источника содержит строчные латинские буквы, цифры и дефисы. `cost` необязателен. Ссылки хранятся как данные, действительное размещение выполняется на внешней площадке.

`PATCH /vacancies/{id}/publications/{publicationId}` принимает текущую версию размещения и `url`, `cost` или `end: true`. Для очистки стоимости передайте `{"amountMinor":null,"currency":null}` в `cost`. На один источник допускается одно активное размещение вакансии. После завершения можно зарегистрировать новое размещение по тому же источнику. Версия вакансии и её видимость в публичном каталоге при этом сохраняются. Архивную вакансию и завершённые размещения можно просматривать.

Для передачи вакансии другому HR отправьте на `PATCH /vacancies/{id}` только `version` и `recruiterMembershipId`. Операция доступна текущему HR и администратору активной организации, в том числе при отзыве членства прежнего HR. Новое членство должно быть активным и охватывать подразделение вакансии. Успех возвращает 204. Назначение увеличивает версию вакансии и сохраняет состояние, согласование и размещения. Обычное редактирование продолжает возвращать 200 с карточкой. Повторное назначение того же HR с текущей версией возвращает 204 без увеличения версии.

### Шаблоны вакансий

HR и администратор видят шаблоны своей организации. `GET /templates/vacancy` поддерживает `page`, `pageSize`, `search` по названию и сортировки `-updatedAt`, `updatedAt`, `name`, `-name`. `GET /templates/vacancy/{id}?version=1` возвращает указанную редакцию, без `version` — последнюю. Ответ содержит `id`, `version`, `createdAt` и `draft` с полями `name`, `title`, `location`, `employmentType`, `content`.

Администратор передаёт `draft` как тело `POST /templates/vacancy`. Для новой редакции `PATCH /templates/vacancy/{id}` принимает текущую `version` и полный объект `draft`. `DELETE /templates/vacancy/{id}?version=2` архивирует шаблон и возвращает 204. Устаревшая версия при изменении даёт 409. Архивный шаблон исключается из списка и создания новых черновиков.

HR может передать в `POST /api/v1/vacancies` объект `template` с `id` и `version`, UUID активного членства руководителя и при необходимости `departmentId`. Сервер копирует поля выбранной редакции в черновик. Поля вакансии без шаблона по-прежнему передаются напрямую. Правки после создания выполняются через `PATCH /vacancies/{id}`. Ссылка `template` в служебной карточке показывает исходную версию. Редактирование и архивирование шаблона сохраняют содержимое уже созданных вакансий.

```json
{
  "template": { "id": "00000000-0000-4000-8000-000000000001", "version": 1 },
  "hiringManagerMembershipId": "00000000-0000-4000-8000-000000000002"
}
```

## Отклики кандидата

Для `POST /api/v1/applications` нужен кандидатский Bearer и заголовок `Idempotency-Key` с новым UUID. Передайте `{"vacancyId":"…"}`. При переходе с внешнего размещения можно добавить `publicationId`, если ссылка содержит UUID действующего размещения именно этой вакансии. Сервер определяет организацию по вакансии. Подать отклик можно на опубликованную вакансию.

Успешная подача возвращает 201 и карточку с `id`, `vacancyId`, `vacancyTitle`, `stageId`, `canonicalStage`, `statusReason`, `version`, `createdAt`, `updatedAt` и `allowedActions`. Начальная версия равна 1, начальный этап — `new`. Используйте `canonicalStage` для отображения этапа, `stageId` считайте непрозрачным UUID. Повторите тот же JSON с тем же ключом при сетевом сбое в пределах 24 часов. Повтор вернёт исходный ответ 201 с тем же `id`. Повтор ключа с другими данными в той же организации или второй активный отклик с новым ключом дают 409. После повтора текущий статус можно получить отдельно.

| Маршрут | Что возвращает |
|---|---|
| `GET /api/v1/me/applications` | Свои отклики. Поддерживает `page`, `pageSize`, `search` по названию вакансии, `stage` и `sort` (`-updatedAt` по умолчанию или `updatedAt`). |
| `GET /api/v1/applications/{id}` | Карточку своего отклика. |
| `GET /api/v1/applications/{id}/timeline` | Страницу событий по порядку версий со `stageId`, `canonicalStage`, `statusReason` и `occurredAt`. |
| `POST /api/v1/applications/{id}/withdraw` | Принимает текущую `version` и возвращает карточку со статусом `withdrawn`. |

Чужой отклик возвращает 404. Устаревшая версия при отзыве даёт 409. Отзыв сохраняет историю и освобождает возможность новой подачи с новым ключом, пока вакансия опубликована.

### Служебный просмотр откликов

Назначенные HR и руководитель получают отклики через `GET /api/v1/applications`. Список учитывает активную организацию, область подразделения и назначение на вакансию. Доступны `page`, `pageSize`, `vacancyId`, `stage`, `search` по названию вакансии или отображаемому имени кандидата и `sort` (`-updatedAt` по умолчанию или `updatedAt`). Фильтр `vacancyId` для вакансии вне области доступа возвращает 404.

По адресу `GET /api/v1/applications/{id}` активный служебный контекст получает `StaffApplicationDetail`. В нём дополнительно есть `candidateId`, `candidateDisplayName` и `publicationId`, если отклик пришёл с размещения. Контакты кандидата остаются вне этой карточки. `GET /api/v1/applications/{id}/timeline` отдаёт ту же историю версий. При смене назначенного HR доступ переходит к новому сотруднику. Кандидатский контекст продолжает получать карточку собственного отклика в прежнем формате.

### Ручная регистрация кандидата и отклика

Назначенный HR отправляет `POST /api/v1/candidates` с `vacancyId`, `displayName` и `email`. Вакансия должна быть опубликована и входить в область доступа HR. Ответ 201 содержит `id`, `vacancyId`, `displayName` и `createdAt`. Сервер хранит контакт в карточке кандидата. Учётная запись для входа при этом не создаётся. Повтор регистрации с тем же именем и email возвращает прежний UUID. Если email в этой вакансии уже записан с другим именем, сервер возвращает 409 `candidate_exists`. При сравнении email регистр не учитывается.

Для отклика по этой записи HR отправляет `POST /api/v1/applications` с `vacancyId`, полученным `candidateId`, при необходимости `publicationId` и заголовком `Idempotency-Key`. Успех — 201 с `StaffApplicationDetail`. Повтор с тем же ключом и телом возвращает исходную служебную карточку. Для нового отклика подходят кандидаты, заведённые для этой вакансии. Кандидатский клиент по-прежнему отправляет только `vacancyId` и необязательный `publicationId`.

### Пакетный импорт

Назначенный HR отправляет JSON на `POST /api/v1/candidates/import`. В теле передаётся один `vacancyId` и массив `rows` из 1–100 строк. В каждой строке нужны `displayName`, `email` и собственный `idempotencyKey` в формате UUID. Поле `publicationId` необязательно. Ответ 200 содержит `succeeded`, `failed` и `rows` с порядковым номером от 1, `candidateId` и `applicationId` при успехе либо `errorCode` при ошибке. Неверная строка не мешает сохранить остальные.

Повторите строку с тем же ключом и данными в течение 24 часов, чтобы получить исходные идентификаторы. Для успешной строки этот ключ закреплён за данными. Изменение данных возвращает `idempotency_conflict`. Ошибки проверки включают `invalid_input`, `invalid_idempotency_key`, `invalid_publication`, `candidate_exists`, `application_exists` и `invalid_transition`. Новые отклики принимаются только для опубликованной вакансии. После сетевого сбоя можно повторить весь пакет. Если вакансия вне области доступа, сервер возвращает 404 для всего запроса.

### Служебный каталог кандидатов

`GET /api/v1/candidates` доступен HR. Принимает `page`, `pageSize`, `search` по отображаемому имени, `vacancyId`, `stage`, `origin` (`selfApplied` или `staffIntake`) и `sort` (`-createdAt` по умолчанию, `createdAt`, `name`, `-name`). Фильтр `stage` требует отклик на указанную или другую доступную вакансию. Без этого фильтра в список попадают и кандидаты, заведённые для доступной вакансии до подачи отклика.

`GET /api/v1/candidates/{id}` возвращает `id`, `displayName`, `origin`, `createdAt`, `applicationCount` и `lastApplicationAt`. `lastApplicationAt` содержит дату последнего изменения доступного отклика или `null`, если откликов в области HR ещё нет. Счётчик также ограничен доступными вакансиями. `GET /api/v1/candidates/{id}/timeline` возвращает страницы событий от новых к старым со ссылкой на отклик и вакансию. Кандидат или фильтр по вакансии вне области HR дают 404. Руководитель работает с откликами назначенных вакансий через `/applications`.

Список и карточка содержат `tags` с `id` и `name` и поле `inReserve`. В списке `tag` фильтрует по точному названию без учёта регистра, `inReserve` принимает `true` или `false`. `POST /api/v1/candidates/{id}/tags` принимает `{"name":"Available"}` и возвращает тег с 200. Повтор с тем же названием возвращает прежний UUID. `DELETE /api/v1/candidates/{id}/tags/{tagId}` удаляет связь и возвращает 204.

`POST /api/v1/candidates/{id}/reserve` помещает кандидата в кадровый резерв, `DELETE` на том же пути завершает период. Оба действия принимаются без тела и возвращают 204. Повтор входа или выхода сохраняет текущий статус. При повторном входе после выхода создаётся новый период резерва.

`GET /api/v1/candidate-segments` показывает личные подборки HR в активном членстве и принимает `page`, `pageSize` и `search` по названию. `POST` принимает `name` и `filters` и возвращает 201 с `id`, `version` и сохранёнными фильтрами. В `filters` можно задать `search`, `vacancyId`, `stage`, `origin`, `tag` и `inReserve`. `PATCH /api/v1/candidate-segments/{id}` принимает текущую `version`, новое `name` и полный объект `filters`. `DELETE` по тому же пути принимает `version` в строке запроса и возвращает 204. Устаревшая версия даёт 409.

`GET /api/v1/candidate-segments/{id}/candidates` пересчитывает результаты по данным каталога и текущим назначениям HR. Работают `page`, `pageSize` и `sort` каталога. Ответ 404 возвращается для чужой подборки или сохранённой вакансии вне доступа. Владелец может убрать фильтр по такой вакансии или удалить подборку.

### Подсказки о дубликатах

`GET /api/v1/candidates/duplicates?candidateId={id}&page=1&pageSize=20` ищет совпадения для доступной записи кандидата. Ответ содержит `candidateId`, `displayName` и `reasons` с одним или несколькими признаками `sameEmail`, `samePhone`, `sameDisplayName`. Email и имя сравниваются без учёта регистра, телефон сравнивается в сохранённом формате E.164. Совпадения по контактам идут перед совпадениями только по имени. Список ограничен текущими назначениями HR. Контакты в ответе отсутствуют. Исходный кандидат вне области доступа даёт 404.

Для подтверждённого вручную объединения назначенный HR отправляет `POST /api/v1/candidates/merge` с `sourceId`, `targetId`, актуальными `sourceVersion`, `targetVersion` и непустым `reason`. Версии доступны в карточках. Успех возвращает 200 с `mergeId`, идентификаторами кандидатов, `targetVersion`, `applicationsMoved` и `occurredAt`. Отклики сохраняют свои UUID и этапы. Их версии увеличиваются, а история получает запись `candidate_merged`. Теги добавляются к целевой карточке, действующий резерв сохраняется. Исходная карточка архивируется для аудита и исчезает из каталога.

Для переноса назначенный HR отправляет `POST /api/v1/applications/{id}/transfer` с `targetVacancyId`, текущей `version` исходного отклика и `reason` длиной до 1000 символов. Успех возвращает 200 с `transferId`, `sourceApplicationId`, `sourceVersion`, `targetApplicationId`, `targetVacancyId`, `targetVersion` и `occurredAt`. Новый отклик начинается на этапе `new` с версией 1. Исходный отклик сохраняет этап и историю, получает `statusReason: application_transferred` и закрывается для отзыва и переноса. Оба отклика доступны своему кандидату.

При 409 проверьте `code`. `version_conflict` означает устаревшую версию, `invalid_transition` — завершённый или уже перенесённый отклик, `vacancy_not_open` — недоступную для приёма целевую вакансию, `application_exists` — действующий отклик на целевую вакансию. При потере ответа сначала перечитайте исходный отклик. HTTP 404 возвращается, если любая из двух вакансий находится вне области назначения HR.

### Шаблоны воронки

Администратор создаёт шаблон через `POST /api/v1/templates/pipeline`. HR и администратор используют список `GET /api/v1/templates/pipeline?page=1&pageSize=20`, актуальную карточку `GET /api/v1/templates/pipeline/{id}` или редакцию `GET /api/v1/templates/pipeline/{id}?version=1`. Список содержит `id`, `name`, `version` и `updatedAt`. Карточка содержит `id`, `version`, `createdAt` и `draft`.

Запрос создания и поле `draft` содержат `name`, упорядоченный массив `stages` и массив `transitions`. Этап содержит `id` (UUID), `name`, `canonicalStage`, опциональный `slaHours` (целое число от 1 до 8760) и опциональный `assigneeRole` (`hr`, `hiringManager`, `interviewer`). Переход задаётся парой `fromStageId` и `toStageId`. Первый этап единственный с каноническим статусом `new`. Остальные этапы должны быть достижимы из него. Из `hired`, `rejected` и `withdrawn` переходы запрещены.

`PATCH /api/v1/templates/pipeline/{id}` принимает `{version,draft}` и создаёт новую редакцию. `DELETE /api/v1/templates/pipeline/{id}?version=2` архивирует шаблон и возвращает 204. Устаревшая версия даёт 409 `version_conflict`. Некорректная схема переходов даёт 400 `invalid_pipeline`. UUID другой организации и архивированные шаблоны возвращают 404.

Назначенные HR и руководитель читают воронку через `GET /api/v1/vacancies/{id}/pipeline`. Ответ содержит `vacancyId`, собственную `version` привязки, `updatedAt` и карточку редакции в `template`. Для вакансии без привязки версия равна 0, а `updatedAt` и `template` равны `null`. Назначенный HR меняет привязку через `PATCH` по тому же адресу с `{version,templateId,templateVersion}`. Для первой привязки передайте `version: 0`. При 409 `version_conflict` перечитайте привязку.

После смены редакции только новые отклики получают её первый этап. Текущие отклики сохраняют свою редакцию, а повторы запроса с тем же ключом возвращают первоначальный UUID этапа. При размещении без привязки используется встроенный этап `new`. Архивирование шаблона сохраняет доступ к уже назначенной редакции через вакансию.

### Переход отклика

Назначенный HR читает допустимые цели в `transitionTargets` служебной карточки отклика, затем отправляет `POST /api/v1/applications/{id}/transition` с `{stageId,version,reason?}`. Для перехода в `rejected` требуется непустое основание до 1000 символов. HTTP 200 возвращает `id`, `stageId`, `canonicalStage`, `statusReason`, новую `version`, `updatedAt`, `stageDueAt` и `stageAssigneeRole`. Срок считается в UTC от входа на этап. Завершённый отклик не имеет активного срока или роли.

Неподдерживаемый переход даёт 409 `invalid_transition`. Устаревшая версия даёт 409 `version_conflict`. Отказ без основания даёт 400 `rejection_reason_required`. В кандидатской карточке и истории при отказе доступен только код `application_rejected`. Служебная карточка содержит `rejectionReason`. Роль ответственного берётся из этапа воронки.

Для отклика без закреплённой редакции встроенная воронка разрешает из `new` перейти в `screening`, `interview` или `rejected`, из `screening` — в `interview` или `rejected`, из `interview` — в `rejected`.

### Решение руководителя и шорт-лист

Назначенный руководитель отправляет `POST /api/v1/applications/{id}/decision` для активного отклика на этапе `screening`, `interview`, `assessment` или `finalDecision`. Запрос с `decision: "shortlist"` содержит текущую `version` и непустой `reason` до 1000 символов. Он увеличивает версию и сохраняет этап. Запрос с `decision: "reject"` также содержит `stageId` из `decisionTargets` служебной карточки. Сервер проводит отклик по допустимому переходу в `rejected`.

HTTP 200 возвращает `applicationId`, `decision`, новую `version`, `stageId`, `canonicalStage` и `occurredAt`. `allowedActions` в карточке руководителя содержит доступные `shortlist` и `reject`. Повторное добавление в шорт-лист с текущей версией даёт 409 `already_shortlisted`. При 409 `version_conflict` перечитайте карточку.

`GET /api/v1/applications?vacancyId={id}&shortlisted=true` возвращает активные отклики из шорт-листа в области назначения HR или руководителя. Служебная карточка показывает `shortlisted` и `shortlistReason`. Кандидатская карточка и история показывают этап и общий код отказа. В истории кандидата версии могут идти с пропусками после внутренних решений.

### Ответственный за этап

Когда служебная карточка отклика возвращает действие `assignStage`, назначенный HR отправляет `PATCH /api/v1/applications/{id}/stage-assignee` с `{version,membershipId,reason}`. `membershipId` — UUID активного членства сотрудника нужной роли и подразделения. Передайте явный `null` для снятия назначения. HTTP 200 возвращает `applicationId`, `stageId`, `version`, `role`, `membershipId` и `updatedAt`. Повтор с актуальной версией и тем же членством сохраняет версию и срок SLA.

Служебная карточка возвращает действующее `stageAssigneeMembershipId`. При отзыве членства, несовпадении области или смене этапа поле возвращает `null`. Список откликов по-прежнему полагается на назначение к вакансии. Ошибка `invalid_assignee` возвращается с 400, `invalid_transition` и `version_conflict` — с 409.

`GET /api/v1/applications/{id}/stage-assignee?page=1&pageSize=20` возвращает назначенным HR и руководителю историю ручных изменений. Запись содержит `version`, `stageId`, `changedByMembershipId`, `previousMembershipId`, `membershipId`, `reason` и `occurredAt`. Автоматическое снятие связано со сменой этапа, отзывом или переносом, эти операции отражены в основной истории отклика.

### Пакетный переход

Назначенный HR отправляет `POST /api/v1/applications/bulk-transition` с заголовком `Idempotency-Key` (UUID) и телом `{"items":[{"applicationId":"…","stageId":"…","version":1,"reason":"…"}]}`. Принимается от 1 до 50 разных откликов. Повтор UUID отклика в одном пакете даёт 400.

HTTP 200 возвращает `items` в исходном порядке. У каждого результата есть `applicationId`, `code` и `transition`. При успехе `code` равен `null`, а `transition` содержит результат одиночного перехода. При ошибке `transition` равен `null`. Возможные коды элемента — `invalid_input`, `not_found`, `version_conflict`, `invalid_transition`, `rejection_reason_required`.

В течение 24 часов повтор с тем же ключом и данными возвращает сохранённый пакет. Смена порядка элементов, данных или членства с прежним ключом даёт 409 `idempotency_conflict`. При утрате доступа к ранее обработанному отклику повтор возвращает 404. Для новой операции используйте новый UUID.

### Фоновые уведомления об откликах

Новые отклики и входящий перенос создают записи для назначенного HR. Переход, отзыв и исходящий перенос создают запись для кандидата с привязанным аккаунтом. Записи формируются асинхронно. HTTP-маршруты списка и отметки прочтения остаются в BE-021.

### Лента задач текущей роли

`GET /api/v1/me/tasks?page=1&pageSize=20&overdueOnly=false` возвращает `{items,page,pageSize,total}` для активного контекста JWT. Элемент содержит непрозрачный `id`, `kind`, `entityType`, доступный `entityId` или `null`, `dueAt` или `null`, `updatedAt` и `overdue`. Сначала идут задачи с ближайшим сроком. Задачи без срока отсортированы по времени обновления. Для фильтра по просрочке используйте `overdueOnly=true`.

| Роль | Виды задач |
| --- | --- |
| Кандидат | `completeResume` ведёт в профиль, когда отсутствуют метаданные резюме. |
| HR | `submitVacancy`, `publishVacancy`, `reviewApplication` для назначенных вакансий. |
| Руководитель | `approveVacancy` и `decideApplication` для назначенных вакансий. |
| Интервьюер | `prepareInterview` для своего назначения на этап. Карточка содержит срок. `entityId` равен `null`. |
| Администратор | `createDepartment`, пока в активной организации нет подразделений. |

Лента рассчитывается по актуальному состоянию. Клиент перечитывает её после изменения задачи, смены контекста или возврата в приложение. Задачи интервью, оценок, офферов и адаптации будут добавляться вместе с соответствующими сценариями.

### Интервью с фиксированным временем

Назначенный HR создаёт интервью через `POST /api/v1/interviews` для активного отклика на этапе `interview`. Тело содержит `applicationId`, `startAt`, `endAt`, `mode`, `locationOrJoinUrl` и `interviewerMembershipIds` (от 1 до 10 уникальных UUID активных членств интервьюеров). Для `online` передайте HTTPS-ссылку, для `inPerson` — место встречи. Время принимается в ISO 8601 со смещением и возвращается в UTC. Ответ 201 содержит карточку в статусе `scheduled` и заголовок `Location`.

`GET /api/v1/interviews` показывает расписание HR, руководителя или приглашённого интервьюера. Кандидат использует `GET /api/v1/me/interviews`. Оба списка принимают `page`, `pageSize`, `from` включительно и `to` исключительно и сортируются по времени начала. `GET /api/v1/interviews/{id}` возвращает `id`, `applicationId`, `startAt`, `endAt`, `status`, `mode`, `locationOrJoinUrl`, `version` и `allowedActions`. Список интервьюеров доступен в карточке назначенным HR и руководителю. Для чужого интервью маршрут возвращает 404.

Внутри организации пересечение по кандидату или интервьюеру даёт 409 `schedule_conflict`. Соседние интервалы разрешены. Конфликт со стадией отклика возвращает 409 `invalid_transition`. Неактивный, чужой или выходящий за область подразделения участник даёт 400 `invalid_participant`.

### Выбор слота интервью

Для записи по слотам HR создаёт интервью с `startAt: null` и `endAt: null` или опускает обе даты. Остальные поля прежние. `POST /api/v1/interviews/{id}/slots` принимает будущие `startAt` и `endAt` и возвращает 201. `GET /api/v1/interviews/{id}/slots?page=1&pageSize=20` возвращает `id`, `startAt`, `endAt`, `available` и `version` для каждого варианта. Слоты доступны тем же пользователям, что и карточка интервью. Занятый или прошедший интервал получает `available: false`.

Кандидат бронирует слот своего интервью через `POST /api/v1/interviews/{id}/book` с телом `{"slotId":"…"}` и заголовком `Idempotency-Key` с UUID. HTTP 200 возвращает `interviewId`, `slotId`, `startAt`, `endAt` и новую `version` интервью. Статус остаётся `scheduled`. Повтор с тем же ключом и данными в течение 24 часов возвращает тот же ответ. Другой слот с прежним ключом даёт 409 `idempotency_conflict`. Занятый, просроченный или конфликтующий слот даёт 409 `slot_taken`. После успешной записи остальные варианты этого интервью становятся недоступны.

### Подтверждение, отмена и перенос интервью

Кандидат подтверждает своё будущее интервью через `POST /api/v1/interviews/{id}/confirm` с `{version}`. Назначенный HR или кандидат отменяет будущее интервью через `POST /api/v1/interviews/{id}/cancel` с `{version,reason}`. HR также может отменить интервью без выбранного времени. Отмена освобождает время участников.

Назначенный HR переносит будущее интервью через `POST /api/v1/interviews/{id}/reschedule` с `{version,startAt,endAt,reason}`. Перенос освобождает старое время и возвращает статус `scheduled`, чтобы кандидат мог снова подтвердить интервью. Конфликт расписания возвращает 409 `schedule_conflict` и сохраняет старую бронь. Для всех трёх действий ответ 200 содержит `id`, `status`, `version`, `startAt` и `endAt`. Текущую версию и доступные действия клиент получает из карточки.

### Завершение и неявка

После окончания времени интервью назначенный HR использует `POST /api/v1/interviews/{id}/complete` с `{version}` или `POST /api/v1/interviews/{id}/no-show` с `{version,reason}`. В обоих случаях доступны интервью со статусом `scheduled` или `confirmed`. Ответ 200 содержит `id`, `status` (`completed` или `noShow`), новую `version`, `startAt` и `endAt`. Коды 409 `invalid_transition` и `version_conflict` означают недопустимое действие или устаревшую версию.

Основание неявки обязательно и доступно назначенным HR и руководителю в поле `noShowReason` служебной карточки. Кандидат и интервьюеры получают итоговый статус. Отклик сохраняет текущий этап.

### План вопросов и критерии панели

Назначенный HR заменяет план через `PATCH /api/v1/interviews/{id}` с телом `{version,plan:{questions,criteria}}`. `version` берётся из карточки интервью. `questions` — до 50 строк по 1000 символов. `criteria` — до 30 объектов `{id,name,interviewerMembershipIds}`. У критерия уникальные UUID и название, а в списке назначений от 1 до 10 активных членств из панели. Порядок вопросов и критериев сохраняется. Пустые массивы допустимы.

`GET /api/v1/interviews/{id}/plan` возвращает `interviewId`, `interviewVersion`, `planVersion`, `questions` и `criteria`. Назначенные HR и руководитель видят распределение целиком. Интервьюер получает общие вопросы и только свои критерии в форме `{id,name}`. Пока план не создан, `planVersion` равна `null`. При правке интервью получает новую версию и сохраняет редакцию плана. Правки доступны до начала интервью и возвращают 409 `invalid_transition` после начала. Устаревшая версия даёт 409 `version_conflict`.

### Оценки и итог интервью

`GET /api/v1/interviews/{id}/evaluations` возвращает `{interviewId,planVersion,version,outcome,items}`, где `version` — версия раунда (1 до закрытия). Элемент `items` содержит `id,interviewId,evaluatorMembershipId,criteriaScores,comment,status,version`. Элемент `criteriaScores` имеет поля `criterionId` и `score` (целое число от 1 до 5). До закрытия раунда интервьюер видит свою оценку, а назначенные HR и руководитель получают пустой список. После закрытия участники панели, назначенные HR и руководитель видят отправленные и заблокированные оценки. Незавершённый черновик доступен только автору. Кандидат получает 403.

С момента начала интервью автор создаёт черновик через `POST /api/v1/interviews/{id}/evaluations` с телом `{criteriaScores,comment}`. Разрешены только критерии его членства из плана. В черновике допустимы неполный набор оценок и `comment: null`. `PATCH /api/v1/interviews/{id}/evaluations/{evaluationId}` с `{version,draft:{criteriaScores,comment}}` заменяет текущий черновик. `POST /api/v1/interviews/{id}/evaluations/{evaluationId}/submit` с `{version}` требует заполнить каждый назначенный критерий и комментарий.

После завершения интервью назначенный руководитель закрывает раунд через `POST /api/v1/interviews/{id}/close-evaluation-round` с `{version,decision,reason,overrideReason?}`. Решения `advance`, `hold`, `reject` относятся к интервью. Этап отклика меняется отдельным действием в воронке. Если обязательные оценки не отправлены, сервер возвращает 409 `evaluations_missing`. При обоснованном исключении руководитель передаёт `overrideReason`. Ответ включает `outcome` с решением, аргументацией, причиной исключения, `missingEvaluatorMembershipIds` и `closedAt`.

При закрытии раунда отправленные оценки получают статус `locked` и новую версию. Автор может исправить заблокированную оценку через тот же PATCH, добавив верхнеуровневое поле `revisionReason` и передав полный набор баллов и комментарий. Сервер сохраняет предыдущую версию и регистрирует аудит. Итог раунда сохраняется. Устаревшая версия оценки или раунда возвращает 409 `version_conflict`.

### Шаблоны заданий

`GET /api/v1/templates/assessment` доступен HR и администраторам в активной организации. Список принимает `page`, `pageSize`, `search`, `type` и `sort` (`-updatedAt`, `updatedAt`, `name`, `-name`). Строка содержит `id,name,type,version,updatedAt`. `GET /api/v1/templates/assessment/{id}?version=1` возвращает указанную редакцию, а без `version` — текущую. Ответ содержит `id,version,createdAt,draft`.

При создании администратор передаёт `POST /api/v1/templates/assessment` с телом `{name,type,content:{instructions,questions,criteria}}`. Типы заданий — `questionnaire`, `test`, `case` и `practicalTask`. Вопрос `{id,prompt,type,required,options}` может быть `freeText`, `singleChoice` или `multipleChoice`. Для выбора требуется от 2 до 12 вариантов `{id,text}`, а для свободного ответа `options` можно опустить. Критерий `{id,name,maxScore}` задаёт верхнюю границу балла от 1 до 100. В шаблоне от 1 до 30 вопросов и от 1 до 30 критериев.

`PATCH /api/v1/templates/assessment/{id}` принимает `{version,draft}` и создаёт новую редакцию. `DELETE /api/v1/templates/assessment/{id}?version=2` архивирует шаблон, скрывая его из каталога. Устаревшая версия даёт 409 `version_conflict`.

### Назначенные задания

Назначенный HR вызывает `POST /api/v1/assessments` с телом `{applicationId,templateId,templateVersion,dueAt}`. Отклик должен быть активен и связан с аккаунтом кандидата. Срок задаётся в ISO 8601 и должен быть в будущем. Сервер возвращает 201 с карточкой и заголовком `Location`. Редакция фиксируется при назначении и остаётся доступной после изменения или архивации шаблона. Повторное назначение того же шаблона на тот же отклик до истечения срока даёт 409 `assessment_exists`. Назначение сохраняет текущий этап отклика.

HR и руководитель используют `GET /api/v1/assessments`, кандидат — `GET /api/v1/me/assessments`. Списки принимают `page`, `pageSize`, `applicationId`, `status`, `search` и `sort` (`dueAt` или `-dueAt`). Элемент списка содержит `id,applicationId,title,type,assignedAt,dueAt,status,version`. С момента дедлайна незавершённое задание возвращается как `expired`.

`GET /api/v1/assessments/{id}` возвращает кандидату `{assessment,instructions,questions,answers}`. Назначенным HR и руководителю доступны также `templateId,templateVersion,criteria,cancellationReason,review`. Назначенный HR отменяет задание до дедлайна через `POST /api/v1/assessments/{id}/cancel` с `{version,reason}`. Ответ содержит поля элемента списка и статус `cancelled`.

Кандидат сдаёт задание через `POST /api/v1/assessments/{id}/submit` с телом `{version,answers}`. Ответ на вопрос имеет `questionId` и `text` для свободного ответа либо `optionIds` для выбора. Каждый обязательный вопрос требует ответа. Для `singleChoice` передайте один UUID варианта, для `multipleChoice` — один или несколько уникальных UUID того же вопроса. Ответ 200 содержит `status: "submitted"`, новую версию и `submittedAt`. До сдачи `submittedAt` и `answers` равны `null`. При просрочке или неподходящем состоянии сервер возвращает 409 `invalid_transition`, при устаревшей версии — 409 `version_conflict`.

Назначенный HR или руководитель проверяет ответы через `POST /api/v1/assessments/{id}/review` с телом `{version,scores,comment}`. Каждый критерий закреплённой редакции требует `{criterionId,score}`, шкала от 0 до `maxScore` включительно. Комментарий обязателен. Ответ 200 переводит задание в `reviewed` и содержит служебный объект `review` с `reviewedAt`, `comment` и `scores` (с `maxScore` в каждом элементе). Кандидату доступны статус и собственные ответы. Этап отклика меняется отдельным действием в воронке.

### Сравнение кандидатов

Назначенные HR и руководитель используют `GET /api/v1/vacancies/{id}/candidate-comparison?templateId={uuid}&templateVersion=1`. Сервер сравнивает активные отклики одной вакансии по редакции, использованной в её заданиях. Список принимает `page`, `pageSize`, `search` по имени и `sort` (`name` или `-name`). Ответ содержит `vacancyId,templateId,templateVersion,title,criteria,items,page,pageSize,total`.

Строка `items` содержит `applicationId,candidateId,displayName,assessmentId,assessmentStatus,scores`. В `scores` передаются объекты `{criterionId,score}`. При нескольких попытках берётся последняя по выбранной редакции. Для непроверенной попытки баллы имеют значение `null`, а выставленный ноль возвращается как `0`. Если задания по выбранной редакции нет, `assessmentId` и `assessmentStatus` равны `null`. Максимальный балл каждого критерия указан в `criteria`.

### Шаблоны офферов

HR и администраторы активной организации читают шаблоны через `GET /api/v1/templates/offer` и `GET /api/v1/templates/offer/{id}?version=1`. Без `version` возвращается текущая редакция. Для списка доступны `page`, `pageSize`, `search` и `sort` (`-updatedAt`, `updatedAt`, `name`, `-name`).

Администратор создаёт шаблон через `POST /api/v1/templates/offer` с телом `{name,compensationMinor,currency,conditions}`. Сумма — положительное 64-битное целое в минимальных единицах валюты. В Android используйте `Long`. Валюта передаётся тремя заглавными латинскими буквами. Ответ содержит `id,version,createdAt,draft`. `PATCH /api/v1/templates/offer/{id}` с телом `{version,draft}` сохраняет новую редакцию. `DELETE /api/v1/templates/offer/{id}?version=2` архивирует шаблон. Устаревшая версия возвращает 409 `version_conflict`. Дата выхода будет задаваться при создании оффера на отклик.

### Черновики офферов

Назначенный HR создаёт черновик через `POST /api/v1/offers` с обязательным заголовком `Idempotency-Key` (UUID). Тело содержит `applicationId`, `startDate` в формате `YYYY-MM-DD` и опциональный `expiresAt` в ISO 8601. Дата выхода должна быть не раньше текущей даты UTC. Срок действия, если указан, должен быть в будущем.

Передайте `template:{id,version}`, `terms:{compensationMinor,currency,conditions}` или оба объекта. При наличии обоих `terms` задаёт условия черновика, а `template` сохраняет ссылку на исходную редакцию. Ответ 201 содержит карточку `draft` с `version: 1` и `revision: 1`. Повтор с тем же ключом и данными в течение 24 часов возвращает исходную карточку. При других данных сервер возвращает 409 `idempotency_conflict`. Другой ключ для отклика с действующим оффером даёт 409 `offer_exists`.

`PATCH /api/v1/offers/{id}` принимает `{version,startDate,expiresAt?,terms?}`. При отсутствии `terms` сохраняются прежние условия. Отсутствующий `expiresAt` очищает срок действия. Успешная правка создаёт новую редакцию и увеличивает версию карточки. Для устаревшей версии сервер возвращает 409 `version_conflict`.

Назначенные HR и руководитель используют `GET /api/v1/offers` (фильтры `applicationId`, `status`, сортировка `updatedAt` и `-updatedAt`), `GET /api/v1/offers/{id}` и `GET /api/v1/offers/{id}/versions`. Списки принимают `page` и `pageSize`. Кандидат получает 404 на карточку неотправленного оффера и на историю редакций.

### Согласование офферов

Назначенный HR отправляет оффер через `POST /api/v1/offers/{id}/submit` с телом `{version}`. Состояние меняется на `pendingApproval`, редакция фиксируется для рассмотрения. Назначенный руководитель использует `POST /api/v1/offers/{id}/approve` с `{version}` или `POST /api/v1/offers/{id}/reject-approval` с `{version,reason}`. Причина возврата обязательна. Автор редакции и отправитель не могут принять решение при переключении на членство руководителя.

Действие увеличивает `version`. После возврата оффер получает статус `draft`, и перед повторной отправкой HR сохраняет новую редакцию. После одобрения статус — `approved`. Обычный PATCH доступен черновику. `lastApproval` содержит последнее действие согласования текущей редакции либо `null`, а история редакций содержит массив `approvals` для каждой редакции.

Для кнопок используйте `allowedActions` с `submit`, `approve` и `rejectApproval`. При устаревшей версии сервер возвращает 409 `version_conflict`, при неподходящем состоянии или истёкших датах для отправки и одобрения — 409 `invalid_transition`.

### Отправленные офферы

Назначенный HR отправляет одобренную редакцию через `POST /api/v1/offers/{id}/send` с `{version}`. Нужен активный отклик с аккаунтом кандидата. Ответ 200 содержит `status: "sent"`, `sentAt` в UTC и новую версию карточки. Редакция и условия сохраняются. Просроченные условия при отправке дают 409 `invalid_transition`.

Кандидат читает свои офферы через `GET /api/v1/me/offers` с параметрами `page`, `pageSize`, `applicationId`, `status` и `sort`. `GET /api/v1/offers/{id}` отдаёт ему `id,applicationId,version,revision,status,compensationMinor,currency,conditions,startDate,expiresAt,sentAt,allowedActions`. Доставка выполняется в личный кабинет. При достижении `expiresAt` статус в списке и карточке становится `expired`.

### Ответ на оффер

Кандидат вызывает `POST /api/v1/offers/{id}/respond` с заголовком `Idempotency-Key` (UUID) и телом `{version,decision,reason?}`. Поддерживаются `accept` и `decline`. Для отказа требуется причина. Кнопку ответа показывайте при наличии `respond` в `allowedActions`.

Ответ 200 содержит `offerId,version,revision,status,respondedAt,reason,onboardingId`. При принятии `status` равен `accepted`, а `onboardingId` указывает на созданную запись адаптации в статусе `planned`. При отказе статус — `declined`, а идентификатор адаптации равен `null`. Используйте исходный ключ и те же данные при повторе в течение 24 часов. Повтор возвращает прежний результат, изменение payload с тем же ключом — 409 `idempotency_conflict`. Просроченный оффер возвращает 409 `invalid_transition`.

В служебной карточке появляется `response:{decision,respondedAt,reason}`. Назначенный HR получает уведомление `offerResponded` со ссылкой на отклик. Подтверждение выхода и чек-лист адаптации относятся к BE-019.

### Пересмотр и отзыв офферов

Назначенный HR вызывает `POST /api/v1/offers/{id}/revise` для одобренного или действующего отправленного оффера с `{version,startDate,expiresAt?,terms?}`. Ответ 200 содержит новый черновик с увеличенными `version` и `revision`. Он проходит согласование и отправку заново. При пересмотре кандидат продолжает видеть последнюю отправленную редакцию как `withdrawn` без кнопки ответа. После повторной отправки карточка показывает новые согласованные условия.

`POST /api/v1/offers/{id}/withdraw` принимает `{version,reason}` и возвращает карточку со статусом `withdrawn`. Причина обязательна и доступна в служебной карточке как `withdrawalReason`. Оффер, который уже получил ответ или истёк, возвращает 409 `invalid_transition`. В служебной истории `/offers/{id}/versions` поле `sentAt` показывает, какие редакции были отправлены.

## Приватная загрузка резюме (BE-017)

Кандидат отправляет `POST /api/v1/documents` с JWT и полями `file`, `purpose=resume`, `ownerId`. Последнее поле содержит `user.id` из ответа `GET /api/v1/me`. Поддерживаются PDF, DOCX, JPEG и PNG размером до 10 МиБ включительно. Формат определяется по расширению и содержимому.

```bash
curl -H "Authorization: Bearer $ACCESS_TOKEN" \
  -F "file=@resume.pdf" -F "purpose=resume" -F "ownerId=$USER_ID" \
  "$BASE_URL/api/v1/documents"
```

Ответ 201 содержит `id,fileName,mediaType,size,scanStatus,createdAt,purpose` и заголовок `Location`. `size` измеряется в байтах. Владелец читает карточку по `GET /api/v1/documents/{id}` и список по `GET /api/v1/me/documents?page=1&pageSize=20`. Чужая карточка возвращает 404, попытка загрузить файл за другого пользователя или из служебного контекста — 403. Превышение лимита даёт 413, отклонённое расширение или сигнатура — 415, недоступность хранилища — 503.

Загрузка возвращает `scanStatus: "pending"`. Чтение карточки показывает результат сканирования, когда он готов. Кандидат скачивает файл со статусом `clean` через `GET /api/v1/documents/{id}/download` с JWT. Ответ 200 содержит байты файла и `Content-Disposition: attachment`. При `pending` или `infected` сервер возвращает 409 `document_not_clean`, при недоступных или повреждённых байтах — 503. Используйте синтетические файлы для проверки этого среза.

`DELETE /api/v1/documents/{id}` возвращает 204 владельцу после удаления метаданных из личного кабинета и постановки объекта в очередь удаления. Следующие запросы карточки или скачивания возвращают 404. Срок автоматического удаления задаётся при развёртывании.

## Шаблоны сообщений (BE-018)

HR и администратор читают шаблоны своей организации через `GET /api/v1/templates/message` и `GET /api/v1/templates/message/{id}?version=1`. Без `version` возвращается текущая редакция. Список принимает `page`, `pageSize`, `search` и `sort` (`-updatedAt` по умолчанию или `updatedAt`).

Администратор создаёт шаблон с полями `name,subject,body`. Ответ 201 содержит `id,version,createdAt,draft`. `PATCH /api/v1/templates/message/{id}` принимает `{version,draft}` и сохраняет новую редакцию. `DELETE /api/v1/templates/message/{id}?version=2` архивирует шаблон и возвращает 204. Конфликт версий даёт 409 `version_conflict`.

Тема занимает одну строку. В теме и теле разрешены переменные `{{candidateName}}`, `{{vacancyTitle}}` и `{{organizationName}}`. Неизвестная или незакрытая переменная даёт 400.

## Переписка по отклику (BE-018)

Назначенный HR отправляет `POST /api/v1/applications/{id}/messages` с JWT. Тело содержит `{template:{id,version}}` или `{subject,body}`. Сервер заполняет шаблон данными отклика и сохраняет текст. Отображайте `subject` и `body` как обычный текст. Если у кандидата ещё нет аккаунта, сервер возвращает 409 `candidate_account_required`.

Кандидат читает свои сообщения через `GET /api/v1/me/messages`, назначенный HR — через `GET /api/v1/applications/{id}/messages`. Списки принимают `page`, `pageSize`, `search` и `sort` (`-createdAt` по умолчанию или `createdAt`). DTO сообщения содержит `id,applicationId,replyToId,direction,subject,body,createdAt`. Значения направления — `toCandidate` и `toRecruiter`.

`POST /api/v1/messages/{id}/reply` принимает `{body}`. Кандидат отвечает на `toCandidate`, назначенный HR — на `toRecruiter`. Ответ на своё направление возвращает 409 `invalid_message_direction`. Создание и ответ возвращают 201. `GET /api/v1/messages/{id}/delivery` возвращает `{messageId,channel:"inApp",status:"delivered",deliveredAt}` после сохранения сообщения в кабинете. Статус означает доступность в кабинете. Для скрытого объекта API возвращает 404.

### Внутренние комментарии

Назначенные HR и руководитель читают и создают комментарии через `GET/POST /api/v1/applications/{id}/comments`. Список принимает `page`, `pageSize`, `search` и `sort` (`-createdAt` или `createdAt`). Для создания передайте `{body,mentionMembershipIds?}`. В ответе 201 приходят `id,applicationId,authorMembershipId,body,mentionMembershipIds,createdAt`. Отображайте тело как обычный текст.

Для упоминания передайте UUID активного членства назначенного HR или руководителя. Повтор одного UUID считается одним упоминанием. Недоступное членство даёт 400 `invalid_mention`. Другой упомянутый участник получает `applicationCommentMentioned` в `GET /api/v1/notifications` с `entityType: "application"` и UUID отклика. Кандидат получает 403 на маршруте комментариев.

### Задача по сообщению

Назначенный HR создаёт одну задачу на сообщение через `POST /api/v1/messages/{id}/follow-up` с `{dueAt}`. Срок должен быть в будущем. Ответ 201 содержит `messageId,applicationId,version,dueAt,updatedAt,completedAt`. `GET` того же маршрута читает текущую карточку. Перенос срока принимает `{version,dueAt}`, завершение — `{version,complete:true}`. Оба действия возвращают 200. Сервер отвечает 409 `version_conflict` на устаревшую версию и 409 `follow_up_completed` при попытке изменить завершённую задачу.

Открытая задача видна назначенному HR в `GET /api/v1/me/tasks`. Её `kind` равен `followUpMessage`, `entityType` — `application`, `entityId` — UUID отклика. Дополнительное поле `messageId` указывает на карточку задачи. Завершённая задача исчезает из ленты.

### Хронология коммуникаций

`GET /api/v1/applications/{id}/communications/timeline` возвращает страницу событий с `kind,resourceId,occurredAt,version`. Поддерживаются `page`, `pageSize` и `sort` (`-occurredAt` по умолчанию или `occurredAt`). В записях нет текста сообщений и комментариев. Маршрут `GET /api/v1/applications/{id}/timeline` продолжает отдавать этапы отклика по прежней схеме.

Назначенный HR видит `messageSent`, `messageReplied`, `commentAdded`, `followUpScheduled`, `followUpRescheduled` и `followUpCompleted`. Назначенный руководитель видит только `commentAdded`. Кандидат видит `messageSent` и `messageReplied` в своей переписке. Для события задачи `resourceId` — UUID сообщения, `version` — версия задачи. Для других событий `version` равна `null`, а `resourceId` указывает на сообщение или комментарий.

Для задач, которые существовали до миграции, хронология начинается с последнего сохранённого состояния. Последующие изменения добавляются отдельными событиями.

### Email-доставка

При отправке сообщения в `POST /api/v1/applications/{id}/messages` назначенный HR может добавить `"sendEmail": true`. Нужны настроенный транспорт и подтверждённый адрес аккаунта кандидата. При недоступном транспорте сервер возвращает 503 `email_unavailable`, при отсутствии подтверждённого адреса — 409 `candidate_email_unavailable`.

`GET /api/v1/messages/{id}/delivery` сохраняет статус личного кабинета. Для HR дополнительно приходит `email:{status,sentAt}`, если была запрошена отправка. Статусы — `pending`, `sent`, `failed`. `sent` означает принятие SMTP-сервером или запись в локальную папку в разработке. Кандидат продолжает получать прежний ответ личного кабинета.

## Адаптация после принятия оффера (BE-019)

Кандидат читает `GET /api/v1/me/onboarding`. В строке `id,applicationId,vacancyTitle,startDate,status,createdAt`. UUID адаптации также возвращается в результате принятия оффера. Дата выхода передаётся в формате `YYYY-MM-DD`.

Назначенные HR и руководитель используют `GET /api/v1/onboardings` и `GET /api/v1/onboardings/{id}`. Служебный ответ добавляет `offerId` и `version`. Оба списка принимают `page`, `pageSize`, `status`, `search` по названию вакансии и `sort` (`startDate` по умолчанию, `-startDate` для обратного порядка). Сервер создаёт адаптацию со статусом `planned`.

Служебная карточка и оба списка возвращают `contacts` как массив объектов с полями `name`, `email` и `phone`. Кандидат видит контакты своей адаптации по принятому офферу.

Назначенный HR меняет плановую дату выхода и контакты через `PATCH /api/v1/onboardings/{id}`. В запросе обязательны текущая `version` и хотя бы одно из полей `startDate` в формате `YYYY-MM-DD` или `contacts`. Переданный массив заменяет контакты целиком в указанном порядке. Массив `[]` очищает список. Допускается до пяти контактов с именем и хотя бы одним каналом связи. Срок задачи фиксируется при её создании.

Пример тела запроса `{"version":4,"startDate":"2027-01-11","contacts":[{"name":"HR","email":"welcome@example.invalid"}]}`. Ответ 200 содержит обновлённую карточку. Повтор с текущей версией и теми же значениями возвращает прежнюю версию. Ответ 409 содержит `version_conflict` для устаревшей версии либо `invalid_transition` для закрытой адаптации.

В день планового выхода или позже по календарю UTC назначенный HR может зафиксировать невыход через `POST /api/v1/onboardings/{id}/no-show` с телом `{"version":5,"reason":"Кандидат не вышел в согласованный день"}`. Ответ 200 содержит служебную карточку со статусом `noShow`, новой версией, `noShowAt` в UTC и `noShowReason`. Причина обязательна, длина до 1000 символов. Маршрут возвращает 409 при устаревшей версии, закрытой адаптации или более ранней дате. Кандидат видит статус `noShow` в `/me/onboarding`. Отклик сохраняет текущий этап, а карточка и чек-лист переходят в режим чтения.

Назначенный HR подтверждает фактический выход через `POST /api/v1/onboardings/{id}/start` с телом `{"version":5}`. Подтверждение доступно с даты планового выхода по календарю UTC, если отклик активен, а адаптация в статусе `ready` или `planned` с пустым чек-листом. Ответ 200 содержит карточку со статусом `started`, временем `startedAt` в UTC и новой версией. В той же транзакции отклик становится `hired`. Кандидат видит время и статус в `/me/onboarding` и новый этап в карточке и истории отклика. Ответ 409 содержит `version_conflict` или `invalid_transition`.

Кандидат добавляет документ в свою открытую адаптацию через `POST /api/v1/documents`. В multipart-запросе передаются `file`, `purpose=onboarding`, собственный `ownerId` и `onboardingId` из `GET /api/v1/me/onboarding`. Ответ 201 включает назначение файла `purpose`, `onboardingId` и `scanStatus`. Проверка и предел 10 МиБ совпадают с резюме. В `GET /api/v1/me/documents` клиент может различать документы по `purpose`.

Кандидат и назначенный HR используют `GET /api/v1/onboardings/{onboardingId}/documents` с `page` и `pageSize`. После результата `clean` скачивание доступно через `GET /api/v1/documents/{id}/download`. Ответ 409 означает, что файл ещё в карантине или заблокирован. Разрешение HR действует и после подтверждённого выхода. После невыхода или отмены файл остаётся доступен владельцу. Удалить его через `DELETE /api/v1/documents/{id}` может кандидат-владелец.

### Чек-лист адаптации

Назначенные HR и руководитель читают `GET /api/v1/onboardings/{id}/tasks` с параметрами `page,pageSize,search,sort`. Доступны `createdAt` по умолчанию и `-createdAt`. HR создаёт задачу через `POST` на тот же путь с телом `{title,assigneeMembershipId,required,dueDate?}`. Ответ 201 содержит `id,assigneeMembershipId,title,required,dueDate,createdAt,completedAt,version`.

HR или руководитель, которому назначена задача, меняет отметку через `PATCH /api/v1/onboardings/{id}/tasks/{taskId}` с телом `{version,completed}`. Сервер отвечает 409 `version_conflict` для устаревшей версии. После добавления первой задачи статус становится `inProgress`, если есть открытая обязательная задача, или `ready`, если обязательные задачи закрыты либо отсутствуют. При повторном открытии обязательной задачи статус возвращается в `inProgress`. Кандидат видит общий статус в `/me/onboarding`.

### Шаблоны чек-листа

HR и администратор читают шаблоны своей организации через `GET /api/v1/templates/onboarding` и `GET /api/v1/templates/onboarding/{id}?version=1`. Список принимает `page,pageSize,search,sort` с `-updatedAt` по умолчанию или `updatedAt`.

Администратор создаёт шаблон через `POST /api/v1/templates/onboarding` с телом `{name,tasks}`. Каждая задача содержит `title,owner,required,dueDaysFromStart?`. Поле `owner` принимает `hr` или `hiringManager`, а срок задаётся числом дней от даты выхода, от −365 до 365. `PATCH /api/v1/templates/onboarding/{id}` с `{version,draft}` создаёт редакцию. `DELETE /api/v1/templates/onboarding/{id}?version=2` архивирует шаблон.

Назначенный HR добавляет задачи выбранной редакции через `POST /api/v1/onboardings/{id}/tasks/apply-template` с телом `{templateId,templateVersion,onboardingVersion}`. Ответ 201 включает `templateId,templateVersion,onboardingVersion,tasks`. Сервер подставляет текущих ответственных вакансии и рассчитывает сроки. Повторное применение той же редакции возвращает 409 `template_already_applied`, устаревшая версия адаптации возвращает 409 `version_conflict`. Архивирование шаблона сохраняет уже созданные задачи.

## Аналитика найма (BE-020)

`GET /api/v1/analytics/overview` и `GET /api/v1/analytics/funnel` принимают обязательные `from` и `to` как время ISO 8601 с секундами, например `?from=2026-12-01T00:00:00Z&to=2027-01-01T00:00:00Z`. Сервер приводит время к UTC. `from` включается, `to` исключается. Дополнительные фильтры `departmentId`, `vacancyId`, `sourceId` пересекаются. Фильтр источника учитывает исходную публикацию отклика. Для подразделения учитывается его поддерево. Ответ возвращает применённые параметры в `filter`.

Сводка возвращает `applications,hired,rejected,withdrawn,hireRate`. В группу входят отклики, созданные в выбранный период. Итоги учитывают этапы, записанные до `to`. `hireRate` равен доле нанятых от всех откликов в группе и принимает `null` при пустой группе. Принятые офферы попадают в `hired` после подтверждения выхода.

Воронка возвращает `applications,stages,rejected,withdrawn`. В каждом шаге `stage,reached,previousReached,conversionFromPrevious`. Отклик считается один раз на каждом каноническом этапе, достигнутом до `to`, включая пользовательские этапы с тем же каноническим значением. Конверсия равна `reached / previousReached`, для первого шага или нулевого знаменателя возвращается `null`. При пропуске этапа доля может превышать единицу. Отказы и отзывы показаны отдельно.

HR и руководитель видят назначенные вакансии. Администратор работает в рамках активной организации и области членства. Кандидат и интервьюер получают 403. Для недоступной вакансии фильтр возвращает нулевые счётчики.

`GET /api/v1/analytics/sources` принимает те же параметры и возвращает `filter,sources`. Строка источника содержит `sourceId,sourceCode,applications,hired,hireRate,applicationsWithoutCost,hiresWithoutCost,costs`. Отклики без исходной публикации образуют строку с `sourceId: null` и `sourceCode: null`.

Стоимость берётся из текущих настроек исходных публикаций, включая завершённые. Каждая публикация с откликами в выбранной группе учитывается один раз целиком. Суммы группируются по валютам. Запись `costs` содержит `currency,costMinor,applications,hired,costPerApplicationMinor,costPerHireMinor`. Знаменатели включают отклики и наймы публикаций с указанной стоимостью в этой валюте. При отсутствии стоимости `costs` равен `null`, при отсутствии наймов `costPerHireMinor` равен `null`. Денежные показатели выражены в минимальных единицах валюты, удельная стоимость может быть дробной. Изменение стоимости публикации обновляет последующие расчёты отчёта.

### Входящие уведомления

`GET /api/v1/notifications?page=1&pageSize=20` с токеном возвращает `{items,page,pageSize,total}`. Элемент содержит `id`, `type`, `title`, `body`, `entityType`, `entityId`, `createdAt` и `readAt`. Список отсортирован от новых сообщений к старым и учитывает контекст токена.

Кандидат и назначенные интервьюеры получают `interviewReminder` в течение 24 часов до начала интервью с выбранным временем. Откройте `GET /api/v1/interviews/{entityId}`, когда `entityType` равен `interview`. После переноса прежнее напоминание скрывается, а новое появится в пределах 24 часов до нового начала. Отмена скрывает напоминание. Уведомления `newApplication` для назначенного HR и `applicationStatusChanged` для кандидата содержат `entityType: "application"`. Отметки прочтения, настройки и push-доставка относятся к BE-021. Сейчас `readAt` имеет значение `null` для новых записей.

Исходная запись должна быть заведена HR без аккаунта. Если у цели есть аккаунт, его подтверждённый email должен совпадать с исходной записью. Два активных отклика на одну вакансию дают `merge_application_conflict` и 409. При конфликте идентичности сервер возвращает `merge_identity_conflict` и 409, при устаревшей версии — `version_conflict`. Недоступная вакансия, карточка или связанный отклик дают 404. Повторы прежней подачи по сохранённому ключу по-прежнему возвращают исходный ответ.

## JWT, обновление и организации

- Access token — подписанный JWT HS256 с `sub`, `sid`, `jti`, `iss`, `aud`, `iat`, `nbf`, `exp`, `role`, `permissions` и, для сотрудника, `organizationId` и `membershipId`. Сервер проверяет подпись, срок, издателя, аудиторию и активную сессию. Номинальный срок access token — 15 минут.
- Refresh token — непрозрачная строка Base64URL. Сессия действует до 30 дней с момента выдачи. Каждый refresh возвращает новую пару. Сериализуйте refresh и смену контекста для одной сессии. После успеха атомарно замените оба токена. При повторном использовании ротированного refresh сервер отзывает семейство. При `refresh_reuse` или окончательном 401 обновления очистите локальную сессию и направьте пользователя на вход.
- Один активный контекст действует на одну сессию. При входе можно сразу указать `membershipId`. Если он отсутствует, сервер выбирает кандидатский контекст для кандидата или доступное служебное членство с предпочтением роли без администрирования. Список для переключения приходит из `GET /me/memberships`. `null` при переключении выбирает личный контекст пользователя с кандидатским аккаунтом. После удачного переключения замените пару токенов и перечитайте `/me` с новым access token. Заголовки клиента не задают организацию.
- Чужая организация возвращает 404, отсутствие права в известном контексте — 403. Ошибки имеют формат `application/problem+json` с `status`, `code`, `traceId` и полями Problem Details. При ошибке валидации может быть `errors`. При 429 учитывайте `Retry-After`. Текст `detail` предназначен для диагностики и интерфейса. Для логики используйте `code` и HTTP-статус.

## Приглашения и демонстрационные пользователи

Администратор может пригласить `hr`, `hiringManager` или `interviewer` в активную организацию. Срок приглашения — 48 часов, восстановительного токена — 30 минут. Оба токена одноразовые. При принятии приглашения владельцем существующего аккаунта требуется его текущий пароль. Ответы API содержат результат, ссылка или токен доставляются отдельно.

В `Development` и `Testing` задайте серверу `AuthDelivery__Directory` как абсолютный приватный каталог с доступом только у оператора. Файлы доставки содержат токен, получателя и время истечения. Передавайте содержимое только адресату через утверждённый защищённый канал. Держите каталог вне публичных директорий, Git и APK. В `Production` файловая доставка отключена, внешний транспорт ещё не подключён.

На подготовленной локальной БД оператор задаёт пароль через `DemoSeed__Password` и выполняет `dotnet run --project src/SmartHire.Api -- --seed-demo` в `Development`. Логины пяти ролей — `candidate@example.invalid`, `hr@example.invalid`, `manager@example.invalid`, `interviewer@example.invalid`, `admin@example.invalid`. `second-hr@example.invalid` принадлежит второй организации. Пароль Android-команда получает через утверждённое хранилище секретов или задаёт самостоятельно на своём локальном seed. Пароль и секрет подписи JWT имеют разные назначения.

## Примеры HTTP

```http
POST /api/v1/auth/login
Content-Type: application/json

{"email":"hr@example.invalid","password":"<полученный отдельно пароль>"}
```

```http
GET /api/v1/me
Authorization: Bearer <accessToken>
```

```http
POST /api/v1/auth/refresh
Content-Type: application/json

{"refreshToken":"<текущий непрозрачный токен>"}
```

```http
POST /api/v1/auth/switch-context
Authorization: Bearer <accessToken>
Content-Type: application/json

{"membershipId":"<UUID из GET /me/memberships>"}
```

## Запуск из терминала

PowerShell 7, из корня проекта. Нужен PostgreSQL и пустая база, предназначенная для SmartHire. Для SDK из `.tools/dotnet` добавьте её в начало `PATH`.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__Postgres = Read-Host 'Строка Npgsql для локальной базы' -MaskInput
$env:Auth__SigningKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$env:AuthDelivery__Directory = Join-Path $env:LOCALAPPDATA 'SmartHire/dev-mailbox'
dotnet restore SmartHire.slnx --locked-mode
dotnet tool restore
dotnet ef database update --project src/SmartHire.Infrastructure --startup-project src/SmartHire.Api
$env:DemoSeed__Password = Read-Host 'Отдельный пароль демонстрационных аккаунтов' -MaskInput
dotnet run --project src/SmartHire.Api -- --seed-demo
Remove-Item Env:DemoSeed__Password
dotnet run --project src/SmartHire.Api --no-launch-profile --urls http://127.0.0.1:5080
```

В другом терминале выполните `curl.exe -i http://127.0.0.1:5080/health/ready` и `curl.exe -fsS http://127.0.0.1:5080/openapi/v1.json`. Для Docker используйте [инструкции запуска Compose](../README.md#запуск-postgresql-и-зависимостей).

## Результаты и границы проверки

Интеграционные сценарии использовали PostgreSQL 17.12. На запущенном Kestrel подтверждены вход и `/me` для пяти ролей, ответ 404 на запрос чужой организации, аудит активной организации, приглашение, сброс пароля и отказ на повторное использование токенов. Отдельный прогон подтвердил создание и согласование вакансии, публичную карточку после публикации и отказ HR другой организации. GitHub Actions поднял полный Compose-стек и подтвердил реальные HTTP-запросы. Подробнее в [журнале разработки](progress.md) и [прогоне Compose](https://github.com/PM7Task/TaskServer/actions/runs/47141537219). Android-сборка и физическое устройство пока не участвовали в проверке. Настраиваемые этапы, другие виды шаблонов и загрузка файла резюме входят в следующие этапы.

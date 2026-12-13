# SmartHire Backend

SmartHire — корпоративная система подбора и найма. Сервер перешёл к этапу S4. Статус задач и результаты проверок записаны в [журнале разработки](docs/progress.md).

## Запуск API

Требуется .NET SDK 10.0.405. Если SDK распакован в папку проекта, перед запуском добавьте папку с `dotnet` в начало `PATH` текущего терминала.

```powershell
dotnet restore SmartHire.slnx --locked-mode
dotnet build SmartHire.slnx --no-restore
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src/SmartHire.Api --no-build --urls http://127.0.0.1:5080
```

Операционные маршруты — `GET /health/live` и `GET /health/ready`. Readiness возвращает 503 до настройки и миграции PostgreSQL. В окружении `Development` доступны `/swagger/index.html` и `/openapi/v1.json`. Сборка обновляет выгрузку `docs/openapi.json`.

## Запуск PostgreSQL и зависимостей

1. Скопируйте `.env.example` в `.env`. Заполните локальные пароли и ключи. Для API в Compose укажите `Host=postgres` в строке подключения.
2. Выполните `docker compose config --quiet` и `docker compose up -d --build`. Compose публикует API и PostgreSQL на loopback. Redis, S3-хранилище и ClamAV доступны в сети Compose. Одноразовый сервис `storage-init` создаёт приватную корзину `smarthire-documents` перед стартом API.
3. Передайте в терминал `ConnectionStrings__Postgres` для той же БД с `Host=127.0.0.1`. Примените миграции отдельной командой на предназначенной для проекта базе.

```powershell
dotnet tool restore
dotnet ef database update --project src/SmartHire.Infrastructure --startup-project src/SmartHire.Api
Invoke-WebRequest http://127.0.0.1:5080/health/ready
```

Для локального запуска API без Compose используется та же переменная окружения. Состояние схемы описано в [документации PostgreSQL](docs/database-schema.md).

Для загрузки резюме без Compose подготовьте приватную S3-совместимую корзину и передайте `Documents__Storage__Endpoint`, `Documents__Storage__Bucket`, `Documents__Storage__AccessKey`, `Documents__Storage__SecretKey` через окружение или user-secrets. При необходимости задайте `Documents__Storage__Region` (по умолчанию `us-east-1`). Используйте HTTPS для удалённого хранилища. При отсутствии настройки или доступа загрузка возвращает 503.

Compose подключает ClamAV по внутренней сети. Для отдельного запуска задайте `Documents__Scanner__Host` и при необходимости `Documents__Scanner__Port` (по умолчанию 3310). Размещайте TCP-порт ClamAV в закрытой сети. Без доступного сканера резюме остаётся в карантине.

Для автоматического удаления резюме передайте согласованный срок в целых днях через `Documents__ResumeRetentionDays`. Без значения действует удаление по запросу кандидата. Для физического удаления используйте отдельную корзину без версионирования или задайте политику удаления старых версий. Хранение резервных копий регулируется отдельно.

## Email по отклику

Email включается отдельно от доставки в личный кабинет. Для локального API задайте `ApplicationEmail__Mode=local` и `ApplicationEmail__Directory` с абсолютным путём к приватной папке. Этот режим доступен в Development и Testing. В Compose задайте `SMARTHIRE_APPLICATION_EMAIL_MODE=local`. Контейнер сохраняет тестовые письма в `/tmp/smarthire-application-email`.

Для SMTP задайте `ApplicationEmail__Mode=smtp`, `ApplicationEmail__Smtp__Host`, `ApplicationEmail__Smtp__From` и при необходимости `ApplicationEmail__Smtp__Port`, `ApplicationEmail__Smtp__Username` и `ApplicationEmail__Smtp__Password`. Используется STARTTLS, порт по умолчанию 587. В Compose используйте эквивалентные переменные `SMARTHIRE_APPLICATION_EMAIL_*` из `.env.example`. Передавайте секреты через окружение или секреты развёртывания.

Для отправки требуется подтверждённый адрес кандидата. Регистрация через публичный API сама по себе адрес не подтверждает. При повторе после сбоя обработчик использует тот же `Message-ID`. Если SMTP принял письмо до сбоя записи статуса, провайдер может принять повтор.

## Проверки

```powershell
dotnet test SmartHire.slnx --no-build
dotnet format SmartHire.slnx --no-restore --verify-no-changes
```

`SMARTHIRE_TEST_CONTAINERS=1` включает проверку на PostgreSQL через Testcontainers. Для проверки на отдельном локальном экземпляре PostgreSQL задайте `SMARTHIRE_TEST_POSTGRES` со строкой подключения к служебной базе, обычно `postgres`. Тесты создают и удаляют собственные базы `smarthire_test_*`. Тестовому пользователю требуется право `CREATEDB`.

## Демонстрационные аккаунты

После миграций задайте `DemoSeed__Password` через окружение и выполните `dotnet run --project src/SmartHire.Api -- --seed-demo` в `Development` или `Testing`. Пароль должен соответствовать правилам Identity, включая длину от 12 символов. Храните его в защищённом локальном хранилище и передавайте процессу через переменную окружения.

Кандидат, HR, руководитель, интервьюер и администратор используют адреса `candidate`, `hr`, `manager`, `interviewer` и `admin` в домене `@example.invalid`. `second-hr@example.invalid` относится ко второй организации. Повторный запуск сохраняет уже созданные записи и пароли.

Для входа задайте `Auth__SigningKey` в окружении API или `AUTH_SIGNING_KEY` в `.env` для Compose. Значение состоит из 32–64 случайных байт в Base64. При необходимости задайте `Auth__Issuer` и `Auth__Audience`. Отправьте email и пароль в `POST /api/v1/auth/login` и используйте ответ `accessToken` в заголовке `Authorization: Bearer …`. Для выбора конкретного служебного контекста передайте `membershipId`. Контракт поддерживаемых операций опубликован в [OpenAPI](docs/openapi.json).

Инструкции для мобильной команды и настройка локальной доставки приглашений и восстановления находятся в [ANDROID_HANDOFF.md](docs/ANDROID_HANDOFF.md).

Access token действует до 15 минут. Refresh token ротируется, срок сессии ограничен 30 днями. При повторном использовании уже ротированного токена сервер отзывает сессию. Клиент должен сериализовать запросы refresh для каждой сессии и хранить только последнюю пару токенов.

Структура решения описана в [архитектуре](docs/architecture.md). Требования к `/api/v1` зафиксированы в [общем контракте версии 1.0](docs/SHARED_CONTRACT.md).

Для согласования с Android доступен [план OpenAPI](docs/openapi-planned.json) с маршрутами и примерами из контракта. [Схема работающих маршрутов](docs/openapi.json) формируется при сборке. Детальные DTO каждой операции уточняются при реализации её сценария.

# SmartHire Backend

SmartHire — корпоративная система подбора и найма. В этой рабочей копии начат этап S0 и доступна проверка работоспособности процесса API. Статус задач и блокеры записаны в [журнале разработки](docs/progress.md).

## Запуск API

Требуется .NET SDK 10.0.404. Для SDK, распакованного в `.tools/dotnet`, перед запуском добавьте эту папку в начало `PATH` текущего терминала.

```powershell
dotnet restore SmartHire.slnx --locked-mode
dotnet build SmartHire.slnx --no-restore
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src/SmartHire.Api --no-build --urls http://127.0.0.1:5080
```

Поддерживаемый операционный маршрут — `GET /health/live`. В окружении `Development` доступны `/swagger/index.html` и `/openapi/v1.json`. Сборка обновляет выгрузку `docs/openapi.json`.

## Проверки

```powershell
dotnet test SmartHire.slnx --no-build
dotnet format SmartHire.slnx --no-restore --verify-no-changes
```

Структура решения описана в [архитектуре](docs/architecture.md). Требования к `/api/v1` зафиксированы в [общем контракте версии 1.0](docs/SHARED_CONTRACT.md).

Для согласования с Android доступен [план OpenAPI](docs/openapi-planned.json) с маршрутами и примерами из контракта. [Схема работающих маршрутов](docs/openapi.json) формируется при сборке. Детальные DTO каждой операции уточняются при реализации её сценария.

# Архитектура SmartHire

Модульный монолит ASP.NET Core на .NET 10. Слои `Domain`, `Application`, `Infrastructure` и `Api` собраны в отдельных проектах одного решения.

```mermaid
graph TD
  Api --> Application
  Api --> Infrastructure
  Infrastructure --> Application
  Application --> Domain
```

В `Domain` размещаются бизнес-правила, в `Application` — сценарии и интерфейсы, в `Infrastructure` — реализации работы с хранилищами и внешними системами, в `Api` — HTTP и сборка зависимостей. Архитектурные тесты контролируют ссылки между проектами. Первый операционный маршрут и документация API работают непосредственно в `Api`.

`GET /health/live` проверяет процесс. `GET /health/ready` требует доступный PostgreSQL, применённые миграции и доступ к таблице организаций. Набор зависимостей readiness будет расширяться при подключении обязательных сервисов.

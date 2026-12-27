# Удаление Kafka из GallowsGame

Текущая версия проекта работает без Kafka. PostgreSQL — единственное постоянное хранилище игрового состояния.

## Что удалено из исполняемого проекта

- В `compose.yaml` остались только PostgreSQL и API; контейнеров брокера и init-контейнеров нет.
- В `GallowsGame.csproj`, `Program.cs` и конфигурации нет Kafka-клиента, producer/consumer, адреса брокера или параметров топика.
- В `Services/GallowsGameService.cs` удалены `AddSessionSnapshotToOutbox`, `SessionSnapshot`, вызовы создания снимков состояния и параметр `IConfiguration`.
- Текущая EF-модель не содержит `OutboxMessage`/`OutboxMessages`.
- Миграция `20261227071238_AlphaVersion` удаляет таблицу `OutboxMessages` из базы данных.

## Почему старые миграции с Outbox оставлены

`20261226100000_ReworkRoomsSecurityAndOutbox` — часть исторической цепочки EF Core. Она нужна базам, которые обновляются с более ранней версии: сначала создаёт таблицу Outbox, а следующая миграция `20261227071238_AlphaVersion` удаляет её. Старые уже применённые миграции нельзя просто выкинуть или переписать: это может нарушить сопоставление с таблицей `__EFMigrationsHistory` и обновление существующей БД. Упоминания Outbox в этих двух миграциях — только история схемы, а не работающая функциональность.

## Перезапуск

Из каталога с `compose.yaml`:

```bash
docker compose down --remove-orphans
docker compose up -d --build
docker compose ps
docker compose logs -f api
```

Миграция применяется приложением при старте. Данные PostgreSQL сохраняются, потому что команда `down` выполняется без `-v`. Старый volume Kafka, если он остался от прежней версии Compose, не используется и не подключается. Его можно найти так:

```bash
docker volume ls
```

Удаляй только точно опознанный старый volume Kafka. Не удаляй `postgres_data`.

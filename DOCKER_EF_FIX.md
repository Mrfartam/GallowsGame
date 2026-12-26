# Исправление запуска GallowsGame: Docker и EF Core

В текущем архиве исправлены обе причины из лога.

## 1. `libgssapi_krb5.so.2` отсутствует

В финальной стадии `Dockerfile` установлен Debian-пакет `libgssapi-krb5-2`, который содержит указанную библиотеку. Одного изменения Dockerfile недостаточно: нужно обязательно пересобрать API image без Docker-кэша.

## 2. EF Core не находит `User.GuestRooms` в snapshot

Предыдущий исправленный архив всё ещё содержал ошибочную конфигурацию `Navigation("GuestRooms")`; это было неполное исправление.

В текущем архиве обновлены:

- `Migrations/GallowsGameDBContextModelSnapshot.cs`
- `Migrations/20261226100000_ReworkRoomsSecurityAndOutbox.Designer.cs`

Вместо проблемной регистрации skip navigations в snapshot таблица `RoomUser` описана как отдельная shared join-сущность: `GuestRoomsId`, `GuestsId`, составной первичный ключ, индекс и два внешних ключа с прежним `ON DELETE CASCADE`. Это соответствует исходной схеме миграции и не меняет структуру PostgreSQL.

Реальная модель приложения не удаляет навигации: `Room.Guests` и `User.GuestRooms` остаются в моделях и Fluent-конфигурации `DBInfrastructure/GallowsGameDBContext.cs`. Сервисы продолжают использовать эти свойства.

Новая миграция не требуется.

## 3. Как применить

1. Распакуйте этот архив в новую чистую папку или замените файлы проекта из архива. Не смешивайте файлы разных версий.
2. Сохраните имеющиеся `.env`, `secrets/` и Docker volumes.
3. Из папки, где находится актуальный `compose.yaml`, выполните:

```bash
docker compose build --no-cache --pull api
docker compose up -d --force-recreate api
docker compose logs -f --tail=100 api
```

Для проверки наличия библиотеки в собранном runtime-образе можно выполнить:

```bash
docker compose run --rm --no-deps --entrypoint sh api -lc 'ldconfig -p | grep libgssapi_krb5.so.2'
```

Если в логах всё ещё появляется прежний текст ошибки snapshot, почти наверняка используется не тот каталог/compose project или старый исходный код: проверьте, что в обоих snapshot-файлах отсутствует `Navigation("GuestRooms")`, затем повторите сборку без кэша.

Не используйте `docker compose down -v`: это удалит данные PostgreSQL и Kafka.

## Ограничение проверки

В среде подготовки архива отсутствуют .NET SDK и Docker CLI. ZIP проверен на целостность и содержимое файлов, но `dotnet build`, `dotnet ef migrations has-pending-model-changes` и запуск контейнеров здесь выполнить не удалось. После запуска проверьте логи API. Если появляется другая ошибка SQL после успешного построения snapshot, нужен полный текст внутреннего исключения PostgreSQL.

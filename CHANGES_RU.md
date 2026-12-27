# GallowsGame

GallowsGame is an ASP.NET Core 10 game application with a static frontend and PostgreSQL.

## Game rules represented by the backend

### Daily challenge

- `POST /api/game/daily/session` creates today's UTC challenge if necessary and returns the current user's existing session or creates a new one.
- Everyone receives the same challenge word for the UTC date; every user has a separate attempt.
- A guess response includes daily statistics. The frontend should show the result and statistics when `Session.Status` becomes `Win` or `Fail`.
- Daily words are taken from valid imported dictionary entries (`IsCustomWord = false`, with at least one Cyrillic or Latin letter and no control characters). Once every valid dictionary word has been used, the cycle is reset.

### Rooms

- A room creator supplies the title. The server stores its uppercase invariant form and returns a GUID.
- A title may be any length. It must contain at least one Latin or Cyrillic letter; control characters are rejected. Case is normalized to uppercase, while spaces, punctuation, digits and symbols are retained and displayed without guessing.
- The creator is an observer and cannot join their own room as a player. The creator's room view lists every guest; a legacy membership without a session is represented with `session: null` until that guest opens the invite link again.
- A shareable invite URL is `https://your-host/room/{roomId}`. The server redirects it to the frontend with the GUID as a pending room ID. After authentication, the frontend opens `GET /api/game/rooms/{roomId}`.
- Opening `GET /api/game/rooms/{roomId}` is idempotent and performs the invite flow: the creator sees the room and guest progress; any other authenticated user is automatically added as a guest and receives their own persistent game session. `POST /api/game/rooms/{roomId}/join` remains available for explicit join/resume calls.
- A guest can pause simply by stopping requests and resume from the guest-only list `GET /api/game/rooms` or by opening the invite URL again. The guest list returns the masked word, status, mistakes, guessed letters and wrong letters. Creators can open their own rooms from `GET /api/game/rooms/created`, copy the same invitation URL again, and observe guest progress. Each guest's progress is independent.
- When a guest wins or loses, the whole title is returned. The creator can inspect each guest's letters, mistakes and status through `GET /api/game/rooms/{roomId}`.
- Room deletion creates persistent notices for affected participants. The frontend should request `GET /api/game/room-deletion-notices` on login/startup and poll it while active if it should show deletion while the user is already online. A notice is marked read with `POST /api/game/room-deletion-notices/{noticeId}/acknowledge`.
- The API performs basic title validation, not automatic profanity moderation. Admins review the paginated room list and delete inappropriate rooms manually.

All titles and guessed letters are normalized with invariant uppercase. Letter guesses are case-insensitive. Only Latin A-Z and Cyrillic А-Я/Ё are guessable; all other characters are immediately visible.

## Docker deployment (Linux VPS)

Requirements: Docker Engine 20.10.4 or newer and the Docker Compose V2 plugin. 

1. Copy `.env.example` to `.env` and set `ADMIN_LOGIN`.
2. Create secrets:

   ```bash
   mkdir -p secrets
   umask 077
   openssl rand -hex 32 > secrets/postgres_password.txt
   openssl rand -base64 48 > secrets/jwt_secret.txt
   printf '%s' 'SET_A_STRONG_ADMIN_PASSWORD' > secrets/admin_password.txt
   chmod 700 secrets
   chmod 444 secrets/*.txt
   ```

   Keep the `secrets` directory owned by the account that runs Docker. The directory is private on the host; the files are made readable to the non-root API process inside its container. Do not commit `.env` or `secrets/`.

3. Validate configuration and start:

   ```bash
   docker compose config
   docker compose up -d --build
   ```

4. The API listens inside the container on port 8080. By default Compose binds it to `127.0.0.1:8080` on the VPS. Put Nginx/Caddy or another TLS reverse proxy in front of it. To bind another host address, set `API_BIND_ADDRESS` in `.env`; do not expose plain HTTP publicly.


If the API image is updated (for example, to add a missing native runtime library), rebuild it without cache and recreate only the API container:

```bash
docker compose build --no-cache --pull api
docker compose up -d --force-recreate api
docker compose logs -f --tail=100 api
```

Do not run `docker compose down -v` during an application update: it removes the PostgreSQL volume.

The API applies EF Core migrations during startup and creates the initial administrator if `ADMIN_LOGIN` and the admin password secret are configured and no account with that normalized name exists. An existing account is never overwritten or silently promoted; choose an unused `ADMIN_LOGIN` on first deployment. The initial admin is created only once; changing `admin_password.txt` later does not reset an existing database account. Change account data through the application or directly in the database as appropriate.

Before applying this version to an existing database, check for values that would prevent the new unique indexes from being created:

```sql
-- User names that collide after case normalization:
SELECT upper("Name") AS normalized_name, count(*)
FROM "Users"
GROUP BY upper("Name")
HAVING count(*) > 1;

-- Multiple daily challenge rows for the same date:
SELECT "Date", count(*)
FROM "Challenges"
GROUP BY "Date"
HAVING count(*) > 1;

-- Game sessions whose user no longer exists (the new migration adds this FK):
SELECT gs."Id", gs."UserId"
FROM "GameSessions" gs
LEFT JOIN "Users" u ON u."Id" = gs."UserId"
WHERE u."Id" IS NULL;

-- Game sessions whose word no longer exists (the new migration adds this FK):
SELECT gs."Id", gs."WordId"
FROM "GameSessions" gs
LEFT JOIN "Words" w ON w."Id" = gs."WordId"
WHERE w."Id" IS NULL;

-- Unexpected legacy roles to review before migration:
SELECT DISTINCT "Role"
FROM "Users"
WHERE "Role" NOT IN ('Admin', 'User', 'Banned');
```

Resolve any returned duplicates and orphaned references before starting the new API. Map any unexpected legacy role values to `User` or `Admin` deliberately before migration. The migration converts legacy `Role = 'Banned'` users to `Role = 'User', IsBanned = true`. Older room sessions did not contain a `RoomId`, so they cannot be reliably assigned to rooms when multiple rooms share a word. All legacy non-daily sessions with no `RoomId` are preserved but are not linked to the new room flow. Existing guest memberships are retained; when a guest opens a room again, the join endpoint creates their new room-specific session. This means their old, unlinked attempt is not resumed automatically.

Only the API is published. PostgreSQL stay on a private Docker bridge network. Back up the `postgres_data` volume. This is a single-node deployment, not a high-availability setup.

## Persistence

PostgreSQL is the only persistence service and the source of truth for users, rooms, daily challenges, game sessions and room-deletion notices. Game state is read and updated directly through the API and PostgreSQL. There is no message broker, background event publisher, or secondary session-state store.

## API contract

All routes below require `Authorization: Bearer <token>` unless marked public. JSON property names are camel-cased by ASP.NET Core's default serializer.

### Authentication

| Method | Route | Purpose |
|---|---|---|
| POST | `/api/auth/register` | Public registration: `{ "name": "Player", "password": "..." }` |
| POST | `/api/auth/login` | Public login; returns `{ token, user }` |
| GET | `/api/auth/me` | Current account, role, ban flag, UTC streak/date |

Usernames preserve their entered spelling, but uniqueness/login use an invariant uppercase copy. New usernames may contain Unicode letters, combining marks, digits, dot, underscore and hyphen; whitespace and emoji are rejected. Passwords must contain at least 8 characters and no more than 72 UTF-8 bytes (BCrypt input limit). Registration does not count as a login streak day; the streak starts at 1 on the first successful login. Login normalization does not re-validate the new-name character rules, so existing accounts created under older rules can still sign in.

### Gameplay

| Method | Route | Purpose |
|---|---|---|
| POST | `/api/game/daily/session` | Get or create today's daily session and statistics |
| GET | `/api/game/daily/stats/{challengeId}` | Current statistics for a challenge |
| GET | `/api/game/sessions/{sessionId}` | Get the caller's session |
| POST | `/api/game/sessions/{sessionId}/guesses` | Guess one letter: `{ "letter": "А" }` |
| POST | `/api/game/rooms` | Create a room: `{ "word": "TITLE" }`; returns `roomId` |
| POST | `/api/game/rooms/{roomId}/join` | Join/resume a room and get the caller's session |
| GET | `/api/game/rooms/{roomId}` | Opens invite: creator sees guest statuses; everyone else is automatically joined and sees their own game state |
| GET | `/api/game/rooms` | Guest-only list of rooms the caller has joined, for resuming play |
| GET | `/api/game/rooms/created` | Rooms created by the caller, including guest count and word |
| DELETE | `/api/game/rooms/{roomId}` | Creator deletes own room; admin may delete any room |
| GET | `/api/game/room-deletion-notices` | Unacknowledged room deletion notices |
| POST | `/api/game/room-deletion-notices/{noticeId}/acknowledge` | Acknowledge a notice |

Guess responses contain `session` and optional `dailyStats`. `session` contains `displayWord`, `guessedLetters`, `wrongLetters`, `mistakesCount`, `maxMistakes`, `status`, `dailyChallengeId`, `roomId` and `version`. Status values are `Play`, `Win` and `Fail`.

### Administration

All `/api/admin/*` routes require a current, unbanned account with role `Admin`. If an already-authenticated account is banned, the claim-refresh middleware returns HTTP 403 with `isBanned: true` and the ban reason, allowing the frontend to show a dedicated blocked-account screen. The login endpoint also returns HTTP 403 for banned accounts.

| Method | Route | Purpose |
|---|---|---|
| POST | `/api/admin/words` | Import CSV as multipart field `file`; CSV header must be exactly `Word`, with one column and one word/phrase per non-empty row (UTF-8, max 10 MiB) |
| GET | `/api/admin/users?page=1` | Users, fixed page size 10 |
| GET | `/api/admin/users/{userId}` | User details and created/guest room lists |
| GET | `/api/admin/rooms?page=1` | Rooms, fixed page size 10 |
| GET | `/api/admin/rooms/{roomId}` | Room details, creator and guest sessions |
| PUT | `/api/admin/users/{userId}/role` | Set role: `{ "role": "User" }` or `{ "role": "Admin" }` |
| PUT | `/api/admin/users/{userId}/ban` | Set ban: `{ "isBanned": true, "reasonForBan": "..." }` |
| DELETE | `/api/admin/rooms/{roomId}` | Delete any room and create notices |

Role is independent from ban state. Existing JWTs are checked against the database on each authenticated request, so role changes and bans take effect without waiting for token expiration.

## Development

For local `dotnet run`, provide `JwtSettings:Secret` (at least 32 UTF-8 bytes) through .NET User Secrets or environment variables, plus a working PostgreSQL connection string. 

OpenAPI is mapped at `/openapi/v1.json` in Development. `/` serves the frontend from `wwwroot` (`index.html`, `styles.css`, and `app.js`). The on-screen keyboard uses the active keyboard layout through the browser Keyboard API when available; otherwise it defaults to the browser UI locale and can be switched manually. Physical key input uses the actual `KeyboardEvent.key` produced by the system layout.


## Dictionary management in the admin UI

Open **Модерация → Словарь** and select a `.csv` file. The file must be UTF-8 and contain exactly one column. The first row must be the header `Word`; each following non-empty row contains one word or title. Example:

```csv
Word
NARUTO
ONE PIECE
"RE:ZERO"
ДОКТОР СТОУН
```

CSV fields containing commas or quotes must use standard CSV quoting. Newlines/control characters inside a word are not allowed by the word validation rules. The file size limit is 10 MiB. Imported words are normalized to invariant uppercase. Existing words and duplicates in the same file are skipped; import appends to the dictionary and does not delete existing entries. The API response contains `readCount`, `addedCount` and `skippedCount`.

## Deleting rooms and their custom words

Deleting a room also removes its room sessions and, within the same PostgreSQL transaction, removes its custom `Word` row when no other room, game session or daily challenge references that word. Daily dictionary words (`IsCustomWord = false`) are never removed by room deletion. The API returns `wordDeleted` so the UI can report whether custom-word cleanup completed. An old unlinked session referencing the same word prevents deletion, because the legacy session cannot always be attributed to a specific room safely. No database migration is required for this cleanup; the foreign keys remain `Restrict` to protect shared dictionary/daily-challenge words.


---

# Дополнение от 26.12.2026 — управление словарём и удаление пользовательских слов

## 1. Административный интерфейс словаря

- Вкладка «Модерация» получила третью вкладку «Словарь» рядом со списками пользователей и комнат.
- Добавлена форма выбора CSV-файла и загрузки его в `POST /api/admin/words` через `multipart/form-data` с полем `file`.
- Добавлена проверка расширения `.csv`, пустого файла и ограничения размера 10 МБ до отправки.
- На странице показан формат CSV: UTF-8, один столбец, первая строка — заголовок `Word`, далее одно слово/название на каждой непустой строке с хотя бы одной русской или английской буквой.
- Добавлен пример CSV и кнопка скачивания готового шаблона `gallows-words-template.csv`.
- Указано, что кавычки/запятые внутри поля оформляются по стандартным правилам CSV, а управляющие символы и переносы строк внутри самого слова запрещены.
- После импорта интерфейс показывает количество прочитанных строк, добавленных новых слов и пропусков (дубликатов/уже существующих записей).
- Уточнено, что импорт дополняет словарь и не удаляет существующие записи. Существующая нормализация и дедупликация в `AdminService.AddNewWordsToDBAsync` сохранены.

## 2. Backend CSV-импорта

- Endpoint `POST /api/admin/words` сохранён на прежнем маршруте и по-прежнему принимает multipart-поле `file`.
- Добавлена явная проверка расширения файла и лимита 10 MiB на весь multipart-запрос.
- CSV читается как UTF-8 с поддержкой BOM.
- Добавлена строгая проверка единственного заголовка `Word` и одного столбца; некорректный CSV возвращает HTTP 400 с объяснением.
- Пустые строки пропускаются. Если после заголовка нет ни одного слова, возвращается HTTP 400.
- Ответ API дополнен `SkippedCount` (JSON: `skippedCount`), кроме `ReadCount` и `AddedCount`.
- Модель данных и таблицы словаря не менялись.

## 3. Удаление комнаты и её пользовательского слова

- `IGallowsGameService.RemoveRoomAsync` и `GallowsGameService.RemoveRoomAsync` теперь возвращают `bool`, показывающий, удалось ли удалить пользовательское слово комнаты.
- Удаление выполняется внутри явной PostgreSQL-транзакции: сначала удаляются комнатные сессии и сама комната, затем проверяются оставшиеся ссылки на её `WordId`.
- Если `Word.IsCustomWord == true` и на слово больше не ссылаются другие комнаты, игровые сессии или ежедневные задания, строка `Words` удаляется отдельным сохранением в той же транзакции.
- Слова ежедневного словаря (`IsCustomWord == false`) при удалении комнаты не удаляются.
- Если сохранилась другая ссылка (в том числе старая сессия без `RoomId`, которую нельзя безопасно отнести к удаляемой комнате), слово оставляется, чтобы не нарушить внешний ключ и не потерять неоднозначные старые данные.
- Контроллеры пользователя и администратора возвращают `wordDeleted`; интерфейс показывает, было ли удалено также пользовательское слово.
- Изменение не требует миграции: ограничения внешних ключей остаются `Restrict`, а очистка зависимых данных выполняется на уровне сервиса в одной транзакции.

## 4. Обновлённые файлы

- `Controllers/AdminController.cs`
- `Controllers/GallowsGameController.cs`
- `Services/GallowsGameService.cs`
- `Services/Interfaces/IGallowsGameService.cs`
- `wwwroot/app.js`
- `wwwroot/styles.css`
- `README.md`
- `CHANGES_RU.md`

Миграция `20261227071238_AlphaVersion` удаляет служебную таблицу `OutboxMessages` из базы данных. `node --check wwwroot/app.js` и статические проверки структуры выполняются отдельно при упаковке. Сборка .NET и интеграционный запуск с PostgreSQL в текущей среде невозможны: .NET SDK и Docker CLI отсутствуют.


## 5. Удаление брокера сообщений

- Удалены сервисы брокера и инициализации топика из Docker Compose, конфигурация подключения и отдельный volume.
- Удалены Kafka-клиент, фоновый publisher, сущность OutboxMessage и добавление событий при изменении игровых сессий.
- PostgreSQL остаётся единственным хранилищем игрового состояния.
- Миграция `20261227071238_AlphaVersion` удаляет таблицу `OutboxMessages`; предыдущие миграции сохранены неизменными как история схемы.
- Подробности и команды перезапуска: `KAFKA_REMOVAL_RU.md`.


---

# Дополнение от 27.12.2026 — визуальные правки и стрик

## Игровой экран

- Перерисованы петля и стул на SVG-виселице: петля стала компактнее и аккуратнее, стул заменён на простую деревянную табуретку. На финальном этапе табуретка по-прежнему исчезает.
- Удалены список ошибочных букв над рисунком и отдельная строка `Ошибки: x / 6 · Угадано букв: x`. Ошибочные и правильные буквы по-прежнему различаются на экранной клавиатуре.
- Статистика ежедневного задания (участники, завершившие, процент побед) сохранена.

## Стрик

- Добавлен `Infrastructure/StreakTracker.cs` — единое правило расчёта серии по UTC-дням.
- `AuthController.Login` сообщает фронтенду, изменился ли стрик, и предыдущее значение.
- `RefreshUserClaimsMiddleware` обновляет стрик при первом авторизованном API-запросе за новый UTC-день. Поэтому действующий JWT не мешает засчитать следующий день. Повторные запросы в этот же день не увеличивают число повторно.
- В верхней панели добавлен постоянный индикатор с огоньком и числом дней. При обновлении стрика показывается короткая анимация с увеличением числа до перехода к ежедневному заданию или комнате.

## Комнаты и favicon

- Заголовки колонок «Я создатель» и «Я гость» приведены к одинаковой высоте; карточки и пустое состояние теперь начинаются на одной линии.
- Добавлен `wwwroot/favicon.svg` с монограммой «В» в стиле существующего логотипа и подключение favicon в `wwwroot/index.html`.

## Изменённые файлы этой доработки

- `Controllers/AuthController.cs` и `DTOs/AuthDTO.cs` — ответ входа с данными об обновлении серии.
- `Infrastructure/StreakTracker.cs` — единое правило расчёта стрика.
- `Middleware/RefreshUserClaimsMiddleware.cs` — обновление серии при первом API-запросе за новый день.
- `Services/GallowsGameService.cs` — удалены последние исполняемые остатки Outbox.
- `wwwroot/app.js`, `wwwroot/styles.css`, `wwwroot/index.html`, `wwwroot/favicon.svg` — интерфейс, анимация и иконка сайта.
- `CHANGES_RU.md`, `KAFKA_REMOVAL_RU.md` — документация.

## Удаление последних остатков Kafka

- Из `Services/GallowsGameService.cs` удалены неиспользуемые `AddSessionSnapshotToOutbox`, `SessionSnapshot`, вызовы генерации снимков и зависимость от `IConfiguration`.
- Исторические миграции `ReworkRoomsSecurityAndOutbox` и `AlphaVersion` сохранены: первая отражает создание старой таблицы, вторая удаляет её. Текущий код и EF-модель Outbox не используют.

## Повторная доработка интерфейса — 27.12.2026

По результатам проверки предыдущей сборки сделаны дополнительные, более заметные изменения:

- `wwwroot/app.js`: индикатор серии теперь явно получает текущее число и доступную подпись; при каждом явном входе показывается короткая заставка с анимированным счётчиком, а при автоматическом обнаружении нового UTC-дня через действующий JWT — отдельная анимация увеличения серии.
- `wwwroot/app.js`: петля перерисована так, чтобы её линия спускалась от перекладины и визуально соединялась с областью головы; табурет получил отдельную сидушку, разведённые ножки и перекладину. В финальной стадии табурет по-прежнему исчезает.
- `wwwroot/styles.css`: индикатор огонька стал крупнее и контрастнее; колонки комнат теперь используют одинаковую flex-структуру и одинаковую высоту заголовков, поэтому список созданных комнат и гостевых комнат начинается на одном уровне.
- `wwwroot/index.html`: добавлены версии `?v=20261227-2` для CSS и JavaScript, чтобы браузер не продолжал использовать закешированные старые файлы.

Счётчик стрика увеличивается не чаще одного раза за UTC-день. Повторный вход в тот же день не увеличивает значение, но всё равно показывает текущую серию с короткой заставкой.


## Исправление расположения виселицы и позы персонажа — 27.12.2026

- `wwwroot/app.js`: у игрового экрана всегда резервируется отдельная область под сообщение о результате. Пока игра продолжается, пустая область сохраняет ту же высоту, поэтому слово не поднимается к нижней линии виселицы и табурету.
- `wwwroot/app.js`: увеличена рабочая область SVG; основание виселицы и табурет остаются выше отдельного блока со словом.
- `wwwroot/app.js`: петля перерисована как узкая петля на уровне шеи. Голова рисуется поверх задней части верёвки и закрывает её внутри контура головы — верёвка больше не выглядит отдельным кольцом над персонажем.
- `wwwroot/app.js`: руки теперь начинаются от плеч. В финальном состоянии руки опускаются вдоль туловища, а ноги становятся почти вертикальными, создавая обмякшую позу.
- `wwwroot/app.js`: табурет получил более низкое сиденье и ножки; положение стоп согласовано с уровнем сиденья. В финальном состоянии табурет скрывается.
- `wwwroot/styles.css`: увеличена высота области рисунка, добавлен постоянный слот результата, обновлены заливка головы и толщина линий конечностей.
- `wwwroot/index.html`: версия ресурсов обновлена до `20261227-3`, чтобы браузер запросил новые CSS и JavaScript вместо кешированной версии.

Проверки: `node --check wwwroot/app.js` прошёл; баланс фигурных скобок в CSS проверен; стадии виселицы 3, 5 и 6 отрисованы в SVG-предпросмотре. Полноценный запуск приложения в браузере с API и сборку .NET в этой среде не выполнял.


## Финальная корректировка головы и отступов результата — 27.12.2026

- `wwwroot/app.js`: голова опущена до уровня плеч и слегка перекрывает верх туловища. Заливка головы рисуется поверх петли, скрывая её внутреннюю часть; нижний край головы соприкасается с контуром тела, поэтому голова и туловище визуально выглядят единым персонажем. Выражение лица на обычной и финальной стадиях сдвинуто вместе с головой.
- `wwwroot/styles.css`: увеличена высота слота результата и добавлены вертикальные внутренние отступы для сообщений «Слово отгадано!» и «Попытки закончились». Теперь текст не должен касаться рисунка сверху или слова снизу.
- `wwwroot/index.html`: версия CSS/JS обновлена до `20261227-4` для сброса кеша.

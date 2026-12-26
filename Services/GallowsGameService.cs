using System.Text;
using System.Text.Json;
using GallowsGame.DBInfrastructure;
using GallowsGame.DTOs;
using GallowsGame.Infrastructure;
using GallowsGame.Models;
using GallowsGame.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GallowsGame.Services;

public class GallowsGameService(GallowsGameDBContext db, IConfiguration configuration) : IGallowsGameService
{
    private const int MaxMistakes = 6;
    private const string Playing = "Play";
    private const string Won = "Win";
    private const string Lost = "Fail";

    public async Task<GuessResultDTO> GuessLetterAsync(int userId, Guid sessionId, char letter)
    {
        letter = char.ToUpperInvariant(letter);
        if (!WordRules.IsGuessableLetter(letter))
            throw new RequestValidationException("Можно вводить только русские или английские буквы.");

        var session = await db.GameSessions
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId)
            ?? throw new NotFoundException("Игровая сессия не найдена.");

        if (session.Status != Playing)
            throw new ConflictException("Игра уже завершена.");

        if (session.GuessedLetters.Contains(letter))
            return await BuildGuessResultAsync(session);

        var word = await db.Words.AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == session.WordId)
            ?? throw new NotFoundException("Слово игровой сессии не найдено.");

        var normalizedWord = word.StringWord.ToUpperInvariant();
        session.GuessedLetters += letter;

        var isPresent = normalizedWord.Any(c =>
            WordRules.IsGuessableLetter(c) && char.ToUpperInvariant(c) == letter);

        if (!isPresent)
        {
            session.WrongLetters += letter;
            session.MistakesCount++;
        }

        var guessed = session.GuessedLetters.ToHashSet();
        var hasUnopenedLetters = normalizedWord.Any(c =>
            WordRules.IsGuessableLetter(c) && !guessed.Contains(char.ToUpperInvariant(c)));

        session.Status = !hasUnopenedLetters ? Won
            : session.MistakesCount >= session.MaxMistakes ? Lost
            : Playing;

        session.Version++;
        session.UpdatedAt = DateTime.UtcNow;
        AddSessionSnapshotToOutbox(session);

        try
        {
            // GameSession and its outbox snapshot are committed in the same DB transaction.
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("Сессия была изменена другим запросом. Обновите её состояние и повторите ход.");
        }

        return await BuildGuessResultAsync(session);
    }

    public async Task<GameSessionDTO> GetSessionAsync(int userId, Guid sessionId)
    {
        var session = await db.GameSessions.AsNoTracking()
            .Include(s => s.Word)
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId)
            ?? throw new NotFoundException("Игровая сессия не найдена.");

        return ToSessionDto(session, session.Word.StringWord);
    }

    public async Task<DailyChallengeSessionDTO> GetOrCreateTodayDailySessionAsync(int userId)
    {
        // Capture the UTC date once so a request crossing midnight cannot create yesterday's
        // challenge and then query for tomorrow's challenge in the same operation.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await EnsureDailyChallengeAsync(today);

        var challenge = await db.Challenges.AsNoTracking()
            .Include(c => c.Word)
            .FirstAsync(c => c.Date == today);

        var session = await db.GameSessions
            .FirstOrDefaultAsync(s => s.UserId == userId && s.DailyChallengeId == challenge.Id);

        if (session is null)
        {
            session = new GameSession
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                WordId = challenge.WordId,
                DailyChallengeId = challenge.Id,
                GuessedLetters = string.Empty,
                WrongLetters = string.Empty,
                MistakesCount = 0,
                MaxMistakes = MaxMistakes,
                Status = Playing,
                Version = 0,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            db.GameSessions.Add(session);
            AddSessionSnapshotToOutbox(session);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // A parallel request created this user's daily session first.
                db.ChangeTracker.Clear();
                challenge = await db.Challenges.AsNoTracking().Include(c => c.Word).FirstAsync(c => c.Date == today);
                session = await db.GameSessions.AsNoTracking()
                    .FirstAsync(s => s.UserId == userId && s.DailyChallengeId == challenge.Id);
            }
        }

        var stats = await GetDailyChallengeStatsAsync(challenge.Id);
        return new DailyChallengeSessionDTO(ToSessionDto(session, challenge.Word.StringWord), stats);
    }

    public async Task<DailyChallengeStatsDTO> GetDailyChallengeStatsAsync(Guid challengeId)
    {
        var challenge = await db.Challenges.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == challengeId)
            ?? throw new NotFoundException("Ежедневное задание не найдено.");

        var sessions = db.GameSessions.Where(s => s.DailyChallengeId == challengeId);
        var participants = await sessions.Select(s => s.UserId).Distinct().CountAsync();
        var completed = await sessions.CountAsync(s => s.Status == Won || s.Status == Lost);
        var wins = await sessions.CountAsync(s => s.Status == Won);
        var winRate = completed == 0 ? 0 : Math.Round(wins * 100d / completed, 1);

        return new DailyChallengeStatsDTO(challenge.Date, participants, completed, winRate);
    }

    private async Task EnsureDailyChallengeAsync(DateOnly today)
    {
        if (await db.Challenges.AnyAsync(c => c.Date == today))
            return;

        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            if (await db.Challenges.AnyAsync(c => c.Date == today))
            {
                await transaction.CommitAsync();
                return;
            }

            var availableWords = await db.Words
                .Where(w => !w.IsCustomWord && !w.WasInDailyChallenge)
                .ToListAsync();
            availableWords = availableWords.Where(IsValidDailyWord).ToList();

            // Once all valid imported dictionary words have appeared, start a new cycle.
            if (availableWords.Count == 0)
            {
                await db.Words
                    .Where(w => !w.IsCustomWord)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(w => w.WasInDailyChallenge, false));
                availableWords = (await db.Words.Where(w => !w.IsCustomWord).ToListAsync())
                    .Where(IsValidDailyWord)
                    .ToList();
            }

            if (availableWords.Count == 0)
                throw new ConflictException("В словаре нет слов для ежедневного задания. Администратору нужно импортировать CSV.");

            var selectedWord = availableWords[Random.Shared.Next(availableWords.Count)];
            selectedWord.WasInDailyChallenge = true;
            db.Challenges.Add(new DailyChallenge
            {
                Id = Guid.NewGuid(),
                Date = today,
                WordId = selectedWord.Id
            });

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            if (!await db.Challenges.AnyAsync(c => c.Date == today))
                throw;
        }
    }

    public async Task<RoomCreatedDTO> CreateRoomAsync(int userId, CreateRoomDTO dto)
    {
        var normalizedWord = WordRules.NormalizeAndValidate(dto.Word);
        var word = new Word
        {
            Id = Guid.NewGuid(),
            StringWord = normalizedWord,
            WasInDailyChallenge = false,
            IsCustomWord = true
        };
        var room = new Room
        {
            Id = Guid.NewGuid(),
            CreatorId = userId,
            WordId = word.Id,
            CreatedAtUtc = DateTime.UtcNow
        };

        db.Words.Add(word);
        db.Rooms.Add(room);
        await db.SaveChangesAsync();

        return new RoomCreatedDTO(room.Id, normalizedWord);
    }

    public async Task<RoomDetailsDTO> JoinRoomAsync(int userId, Guid roomId)
    {
        var room = await db.Rooms
            .Include(r => r.Guests)
            .FirstOrDefaultAsync(r => r.Id == roomId)
            ?? throw new NotFoundException("Комната не найдена. Возможно, она была удалена.");

        if (room.CreatorId == userId)
            throw new ConflictException("Создатель комнаты наблюдает за гостями и не участвует в угадывании.");

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new NotFoundException("Пользователь не найден.");
        var membershipAdded = room.Guests.All(g => g.Id != userId);
        if (membershipAdded)
            room.Guests.Add(user);

        var session = await db.GameSessions
            .FirstOrDefaultAsync(s => s.RoomId == roomId && s.UserId == userId);
        var sessionCreated = session is null;

        if (session is null)
        {
            session = new GameSession
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                WordId = room.WordId,
                RoomId = room.Id,
                GuessedLetters = string.Empty,
                WrongLetters = string.Empty,
                MistakesCount = 0,
                MaxMistakes = MaxMistakes,
                Status = Playing,
                Version = 0,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            db.GameSessions.Add(session);
            AddSessionSnapshotToOutbox(session);
        }

        if (membershipAdded || sessionCreated)
        {
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // Another concurrent join request won the unique index race.
                db.ChangeTracker.Clear();
            }
        }

        return await GetRoomDetailsAsync(userId, roomId);
    }

    // Opening the public invite URL is idempotent: the creator observes the room;
    // every other authenticated user is joined and receives their own resumable session.
    public async Task<RoomDetailsDTO> OpenRoomAsync(int userId, Guid roomId)
    {
        var room = await db.Rooms.AsNoTracking()
            .Where(r => r.Id == roomId)
            .Select(r => new { r.CreatorId })
            .FirstOrDefaultAsync()
            ?? throw new NotFoundException("Комната не найдена. Возможно, она была удалена.");

        return room.CreatorId == userId
            ? await GetRoomDetailsAsync(userId, roomId)
            : await JoinRoomAsync(userId, roomId);
    }

    public async Task<RoomDetailsDTO> GetRoomDetailsAsync(int userId, Guid roomId)
    {
        var room = await db.Rooms.AsNoTracking()
            .Include(r => r.Word)
            .Include(r => r.Guests)
            .FirstOrDefaultAsync(r => r.Id == roomId)
            ?? throw new NotFoundException("Комната не найдена. Возможно, она была удалена.");

        if (room.CreatorId == userId)
        {
            var guestSessions = await db.GameSessions.AsNoTracking()
                .Include(s => s.Word)
                .Where(s => s.RoomId == roomId)
                .ToListAsync();
            var sessionsByUser = guestSessions.ToDictionary(s => s.UserId);

            var guestStatuses = room.Guests
                .Where(g => g.Id != room.CreatorId)
                .OrderBy(g => g.Name)
                .Select(guest =>
                {
                    sessionsByUser.TryGetValue(guest.Id, out var guestSession);
                    return new RoomGuestStatusDTO(
                        guest.Id,
                        guest.Name,
                        guestSession is null ? null : ToSessionDto(guestSession, guestSession.Word.StringWord));
                })
                .ToList();

            return new RoomDetailsDTO(room.Id, room.Word.StringWord.ToUpperInvariant(), true, null,
                guestStatuses, guestStatuses.Count);
        }

        var isGuest = await db.Rooms.AnyAsync(r => r.Id == roomId && r.Guests.Any(g => g.Id == userId));
        if (!isGuest)
            throw new ForbiddenException("Сначала необходимо присоединиться к комнате по приглашению.");

        var session = await db.GameSessions.AsNoTracking()
            .Include(s => s.Word)
            .FirstOrDefaultAsync(s => s.RoomId == roomId && s.UserId == userId)
            ?? throw new NotFoundException("Игровая сессия комнаты не найдена.");

        return new RoomDetailsDTO(room.Id,
            BuildDisplayWord(session.Word.StringWord, session.GuessedLetters, session.Status != Playing),
            false, ToSessionDto(session, session.Word.StringWord), new List<RoomGuestStatusDTO>(), 0);
    }

    public async Task<List<RoomListItemDTO>> GetMyRoomsAsync(int userId)
    {
        // This is the player's resume list: only rooms where the caller is a guest.
        var rooms = await db.Rooms.AsNoTracking()
            .Include(r => r.Word)
            .Where(r => r.Guests.Any(g => g.Id == userId))
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync();

        if (rooms.Count == 0)
            return new List<RoomListItemDTO>();

        var roomIds = rooms.Select(r => r.Id).ToArray();
        var sessions = await db.GameSessions.AsNoTracking()
            .Include(s => s.Word)
            .Where(s => s.UserId == userId && s.RoomId != null && roomIds.Contains(s.RoomId.Value))
            .ToListAsync();
        var sessionsByRoom = sessions.ToDictionary(s => s.RoomId!.Value);

        return rooms.Select(room =>
        {
            sessionsByRoom.TryGetValue(room.Id, out var session);
            if (session is null)
                return new RoomListItemDTO(
                    room.Id,
                    BuildDisplayWord(room.Word.StringWord, string.Empty, false),
                    Playing,
                    0,
                    MaxMistakes,
                    string.Empty,
                    string.Empty);

            return new RoomListItemDTO(
                room.Id,
                BuildDisplayWord(session.Word.StringWord, session.GuessedLetters, session.Status != Playing),
                session.Status,
                session.MistakesCount,
                session.MaxMistakes,
                session.GuessedLetters,
                session.WrongLetters);
        }).ToList();
    }

    public async Task<List<CreatedRoomListItemDTO>> GetCreatedRoomsAsync(int userId)
    {
        var rows = await db.Rooms.AsNoTracking()
            .Where(r => r.CreatorId == userId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Select(r => new
            {
                r.Id,
                Word = r.Word.StringWord,
                GuestCount = r.Guests.Count,
                r.CreatedAtUtc
            })
            .ToListAsync();

        return rows.Select(r => new CreatedRoomListItemDTO(
            r.Id, r.Word.ToUpperInvariant(), r.GuestCount, r.CreatedAtUtc)).ToList();
    }

    public async Task<bool> RemoveRoomAsync(int userId, Guid roomId)
    {
        var actor = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new NotFoundException("Пользователь не найден.");
        var room = await db.Rooms
            .Include(r => r.Word)
            .Include(r => r.Guests)
            .FirstOrDefaultAsync(r => r.Id == roomId)
            ?? throw new NotFoundException("Комната не найдена.");

        var isAdmin = actor.Role == "Admin" && !actor.IsBanned;
        if (room.CreatorId != userId && !isAdmin)
            throw new ForbiddenException("Удалить комнату может только её создатель или администратор.");

        await using var transaction = await db.Database.BeginTransactionAsync();

        var roomSessions = await db.GameSessions.Where(s => s.RoomId == roomId).ToListAsync();
        foreach (var session in roomSessions)
            AddSessionTombstoneToOutbox(session);

        var recipients = room.Guests.Select(g => g.Id).ToHashSet();
        recipients.UnionWith(roomSessions.Select(s => s.UserId));
        if (isAdmin)
            recipients.Add(room.CreatorId);
        recipients.Remove(userId);

        var now = DateTime.UtcNow;
        foreach (var recipientId in recipients)
        {
            db.RoomDeletionNotices.Add(new RoomDeletionNotice
            {
                Id = Guid.NewGuid(),
                UserId = recipientId,
                RoomId = room.Id,
                Word = room.Word.StringWord.ToUpperInvariant(),
                DeletedAtUtc = now,
                DeletedByAdmin = isAdmin
            });
        }

        // First remove room-owned sessions and the room itself. Keeping this in one
        // transaction lets us safely remove its custom word after all FK references vanish.
        db.GameSessions.RemoveRange(roomSessions);
        db.Rooms.Remove(room);
        await db.SaveChangesAsync();

        // Dictionary words are never removed. A room's custom word is deleted only when
        // no other room, game session (including legacy unlinked sessions), or daily
        // challenge still references it.
        var wordId = room.WordId;
        var wordDeleted = room.Word.IsCustomWord
            && !await db.Rooms.AnyAsync(r => r.WordId == wordId)
            && !await db.GameSessions.AnyAsync(s => s.WordId == wordId)
            && !await db.Challenges.AnyAsync(c => c.WordId == wordId);

        if (wordDeleted)
        {
            db.Words.Remove(room.Word);
            await db.SaveChangesAsync();
        }

        // Notices, tombstones, room/session deletion and custom-word cleanup commit atomically.
        await transaction.CommitAsync();
        return wordDeleted;
    }

    public async Task<List<RoomDeletionNoticeDTO>> GetUnreadRoomDeletionNoticesAsync(int userId)
    {
        return await db.RoomDeletionNotices.AsNoTracking()
            .Where(n => n.UserId == userId && n.AcknowledgedAtUtc == null)
            .OrderBy(n => n.DeletedAtUtc)
            .Select(n => new RoomDeletionNoticeDTO(n.Id, n.RoomId, n.Word, n.DeletedAtUtc, n.DeletedByAdmin))
            .ToListAsync();
    }

    public async Task AcknowledgeRoomDeletionNoticeAsync(int userId, Guid noticeId)
    {
        var notice = await db.RoomDeletionNotices
            .FirstOrDefaultAsync(n => n.Id == noticeId && n.UserId == userId)
            ?? throw new NotFoundException("Уведомление не найдено.");

        if (notice.AcknowledgedAtUtc is null)
        {
            notice.AcknowledgedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
    }

    private async Task<GuessResultDTO> BuildGuessResultAsync(GameSession session)
    {
        var word = await db.Words.AsNoTracking().FirstOrDefaultAsync(w => w.Id == session.WordId)
            ?? throw new NotFoundException("Слово игровой сессии не найдено.");
        var dto = ToSessionDto(session, word.StringWord);
        DailyChallengeStatsDTO? stats = session.DailyChallengeId is Guid challengeId
            ? await GetDailyChallengeStatsAsync(challengeId)
            : null;
        return new GuessResultDTO(dto, stats);
    }

    private GameSessionDTO ToSessionDto(GameSession session, string word) => new(
        session.Id,
        BuildDisplayWord(word, session.GuessedLetters, session.Status != Playing),
        session.GuessedLetters,
        session.WrongLetters,
        session.MistakesCount,
        session.MaxMistakes,
        session.Status,
        session.DailyChallengeId,
        session.RoomId,
        session.Version);

    private static string BuildDisplayWord(string word, string guessedLetters, bool revealAll)
    {
        var normalized = word.ToUpperInvariant();
        if (revealAll)
            return normalized;

        var guessed = guessedLetters.ToHashSet();
        var result = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
        {
            if (!WordRules.IsGuessableLetter(character) || guessed.Contains(character))
                result.Append(character);
            else
                result.Append('_');
        }
        return result.ToString();
    }

    private void AddSessionSnapshotToOutbox(GameSession session)
    {
        var topic = configuration["Kafka:SessionStateTopic"] ?? "gallows-session-state";
        var payload = JsonSerializer.Serialize(new SessionSnapshot(
            session.Id,
            session.UserId,
            session.WordId,
            session.RoomId,
            session.DailyChallengeId,
            session.GuessedLetters,
            session.WrongLetters,
            session.MistakesCount,
            session.MaxMistakes,
            session.Status,
            session.Version,
            session.CreatedAt,
            session.UpdatedAt));

        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            Topic = topic,
            MessageKey = session.Id.ToString(),
            AggregateVersion = session.Version,
            Payload = payload,
            IsTombstone = false,
            CreatedAtUtc = DateTime.UtcNow,
            NextAttemptAtUtc = DateTime.UtcNow
        });
    }

    private void AddSessionTombstoneToOutbox(GameSession session)
    {
        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            Topic = configuration["Kafka:SessionStateTopic"] ?? "gallows-session-state",
            MessageKey = session.Id.ToString(),
            AggregateVersion = session.Version + 1,
            Payload = null,
            IsTombstone = true,
            CreatedAtUtc = DateTime.UtcNow,
            NextAttemptAtUtc = DateTime.UtcNow
        });
    }

    private static bool IsValidDailyWord(Word word) =>
        !string.IsNullOrWhiteSpace(word.StringWord)
        && !word.StringWord.Any(char.IsControl)
        && word.StringWord.Any(WordRules.IsGuessableLetter);

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private sealed record SessionSnapshot(
        Guid SessionId,
        int UserId,
        Guid WordId,
        Guid? RoomId,
        Guid? DailyChallengeId,
        string GuessedLetters,
        string WrongLetters,
        int MistakesCount,
        int MaxMistakes,
        string Status,
        long Version,
        DateTime CreatedAtUtc,
        DateTime UpdatedAtUtc);
}

using GallowsGame.DBInfrastructure;
using GallowsGame.DTOs;
using GallowsGame.Infrastructure;
using GallowsGame.Models;
using GallowsGame.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace GallowsGame.Services;

public class AdminService(GallowsGameDBContext _dbContext) : IAdminService
{
    private const int PageSize = 10;
    private static readonly HashSet<string> AllowedRoles = new(StringComparer.Ordinal)
    {
        "User", "Admin"
    };

    public async Task<int> AddNewWordsToDBAsync(IEnumerable<string> words)
    {
        var normalizedWords = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in words)
        {
            if (string.IsNullOrWhiteSpace(input))
                continue;
            normalizedWords.Add(WordRules.NormalizeAndValidate(input));
        }

        if (normalizedWords.Count == 0)
            return 0;

        var existingWords = await _dbContext.Words
            .Where(w => !w.IsCustomWord)
            .Select(w => w.StringWord)
            .ToListAsync();
        var existingSet = existingWords.Select(w => w.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);

        var newWords = normalizedWords
            .Where(word => !existingSet.Contains(word))
            .Select(word => new Word
            {
                Id = Guid.NewGuid(),
                StringWord = word,
                WasInDailyChallenge = false,
                IsCustomWord = false
            })
            .ToList();

        if (newWords.Count == 0)
            return 0;

        _dbContext.Words.AddRange(newWords);
        await _dbContext.SaveChangesAsync();
        return newWords.Count;
    }

    public async Task SetUserRoleAsync(int userId, string role)
    {
        if (!AllowedRoles.Contains(role))
            throw new RequestValidationException("Допустимые роли: User, Admin.");

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new NotFoundException("Пользователь не найден.");

        user.Role = role;
        await _dbContext.SaveChangesAsync();
    }

    public async Task SetUserBanStateAsync(int userId, string reason, bool ban)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new NotFoundException("Пользователь не найден.");

        user.IsBanned = ban;
        user.ReasonForBan = ban ? (reason?.Trim() ?? string.Empty) : string.Empty;
        await _dbContext.SaveChangesAsync();
    }

    public async Task<PagedResult<UserAdminDTO>> GetUsersAsync(int page)
    {
        page = Math.Max(1, page);
        var query = _dbContext.Users.AsNoTracking().OrderBy(u => u.Id);
        var total = await query.CountAsync();
        var skip = (int)Math.Min(((long)page - 1) * PageSize, int.MaxValue);
        var items = await query
            .Skip(skip)
            .Take(PageSize)
            .Select(u => new UserAdminDTO(
                u.Id, u.Name, u.Role, u.IsBanned, u.ReasonForBan, u.DayOfStreak, u.LastEntry))
            .ToListAsync();

        return new PagedResult<UserAdminDTO>(page, PageSize, total,
            (int)Math.Ceiling(total / (double)PageSize), items);
    }

    public async Task<PagedResult<RoomAdminDTO>> GetRoomsAsync(int page)
    {
        page = Math.Max(1, page);
        var query = _dbContext.Rooms.AsNoTracking().OrderByDescending(r => r.CreatedAtUtc).ThenBy(r => r.Id);
        var total = await query.CountAsync();
        var skip = (int)Math.Min(((long)page - 1) * PageSize, int.MaxValue);
        var rows = await query
            .Skip(skip)
            .Take(PageSize)
            .Select(r => new
            {
                r.Id,
                Word = r.Word.StringWord,
                CreatorId = r.Creator.Id,
                CreatorName = r.Creator.Name,
                CreatorRole = r.Creator.Role,
                CreatorIsBanned = r.Creator.IsBanned,
                CreatorBanReason = r.Creator.ReasonForBan,
                CreatorStreak = r.Creator.DayOfStreak,
                CreatorLastEntry = r.Creator.LastEntry,
                GuestCount = r.Guests.Count,
                r.CreatedAtUtc
            })
            .ToListAsync();
        var items = rows.Select(r => new RoomAdminDTO(
            r.Id,
            r.Word.ToUpperInvariant(),
            new UserAdminDTO(r.CreatorId, r.CreatorName, r.CreatorRole, r.CreatorIsBanned,
                r.CreatorBanReason, r.CreatorStreak, r.CreatorLastEntry),
            r.GuestCount,
            r.CreatedAtUtc)).ToList();

        return new PagedResult<RoomAdminDTO>(page, PageSize, total,
            (int)Math.Ceiling(total / (double)PageSize), items);
    }

    public async Task<AdminUserDetailsDTO> GetUserDetailsAsync(int userId)
    {
        var user = await _dbContext.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserAdminDTO(
                u.Id, u.Name, u.Role, u.IsBanned, u.ReasonForBan, u.DayOfStreak, u.LastEntry))
            .FirstOrDefaultAsync()
            ?? throw new NotFoundException("Пользователь не найден.");

        var createdRoomRows = await _dbContext.Rooms.AsNoTracking()
            .Where(r => r.CreatorId == userId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Select(r => new
            {
                r.Id,
                DisplayWord = r.Word.StringWord,
                r.CreatedAtUtc,
                GuestCount = r.Guests.Count
            })
            .ToListAsync();
        var createdRooms = createdRoomRows.Select(r => new UserRoomAdminDTO(
            r.Id, r.DisplayWord.ToUpperInvariant(), r.CreatedAtUtc, r.GuestCount,
            null, null, null, null, null)).ToList();

        var guestRoomRows = await _dbContext.Rooms.AsNoTracking()
            .Where(r => r.Guests.Any(g => g.Id == userId))
            .OrderByDescending(r => r.CreatedAtUtc)
            .Select(r => new
            {
                r.Id,
                DisplayWord = r.Word.StringWord,
                r.CreatedAtUtc,
                GuestCount = r.Guests.Count
            })
            .ToListAsync();

        var guestRoomIds = guestRoomRows.Select(r => r.Id).ToArray();
        var sessions = await _dbContext.GameSessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.RoomId != null && guestRoomIds.Contains(s.RoomId.Value))
            .ToDictionaryAsync(s => s.RoomId!.Value);

        var guestRooms = guestRoomRows.Select(room =>
        {
            sessions.TryGetValue(room.Id, out var session);
            return new UserRoomAdminDTO(
                room.Id,
                room.DisplayWord.ToUpperInvariant(),
                room.CreatedAtUtc,
                room.GuestCount,
                session?.Status,
                session?.MistakesCount,
                session?.MaxMistakes,
                session?.GuessedLetters,
                session?.WrongLetters);
        }).ToList();

        return new AdminUserDetailsDTO(user, createdRooms, guestRooms);
    }

    public async Task<AdminRoomDetailsDTO> GetRoomDetailsAsync(Guid roomId)
    {
        var room = await _dbContext.Rooms.AsNoTracking()
            .Include(r => r.Word)
            .Include(r => r.Creator)
            .Include(r => r.Guests)
            .FirstOrDefaultAsync(r => r.Id == roomId)
            ?? throw new NotFoundException("Комната не найдена. Возможно, она была удалена.");

        var sessions = await _dbContext.GameSessions.AsNoTracking()
            .Include(s => s.Word)
            .Where(s => s.RoomId == roomId)
            .ToDictionaryAsync(s => s.UserId);

        var guests = room.Guests
            .Where(g => g.Id != room.CreatorId)
            .OrderBy(g => g.Name)
            .Select(guest =>
            {
                sessions.TryGetValue(guest.Id, out var session);
                return new RoomGuestStatusDTO(
                    guest.Id,
                    guest.Name,
                    session is null ? null : ToSessionDto(session));
            })
            .ToList();

        var creator = room.Creator;
        return new AdminRoomDetailsDTO(
            room.Id,
            room.Word.StringWord.ToUpperInvariant(),
            room.CreatedAtUtc,
            new UserAdminDTO(creator.Id, creator.Name, creator.Role, creator.IsBanned,
                creator.ReasonForBan, creator.DayOfStreak, creator.LastEntry),
            guests,
            guests.Count);
    }

    private static GameSessionDTO ToSessionDto(GameSession session)
    {
        var word = session.Word.StringWord.ToUpperInvariant();
        var guessed = session.GuessedLetters.ToHashSet();
        var display = session.Status == "Play"
            ? new string(word.Select(c => WordRules.IsGuessableLetter(c) && !guessed.Contains(c) ? '_' : c).ToArray())
            : word;

        return new GameSessionDTO(session.Id, display, session.GuessedLetters,
            session.WrongLetters, session.MistakesCount, session.MaxMistakes,
            session.Status, session.DailyChallengeId, session.RoomId, session.Version);
    }

}

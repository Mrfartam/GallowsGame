namespace GallowsGame.DTOs;

public record UserAdminDTO(
    int Id,
    string Name,
    string Role,
    bool IsBanned,
    string ReasonForBan,
    int DayOfStreak,
    DateTime LastEntry);

public record RoomAdminDTO(
    Guid Id,
    string Word,
    UserAdminDTO Creator,
    int GuestCount,
    DateTime CreatedAtUtc);

public record PagedResult<T>(
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    IReadOnlyList<T> Items);


public record UserRoomAdminDTO(
    Guid RoomId,
    string DisplayWord,
    DateTime CreatedAtUtc,
    int GuestCount,
    string? Status,
    int? MistakesCount,
    int? MaxMistakes,
    string? GuessedLetters,
    string? WrongLetters);

public record AdminUserDetailsDTO(
    UserAdminDTO User,
    IReadOnlyList<UserRoomAdminDTO> CreatedRooms,
    IReadOnlyList<UserRoomAdminDTO> GuestRooms);

public record AdminRoomDetailsDTO(
    Guid RoomId,
    string DisplayWord,
    DateTime CreatedAtUtc,
    UserAdminDTO Creator,
    IReadOnlyList<RoomGuestStatusDTO> Guests,
    int GuestCount);

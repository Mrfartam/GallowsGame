namespace GallowsGame.DTOs;

public record RoomDetailsDTO(
    Guid RoomId,
    string DisplayWord,
    bool IsCreator,
    GameSessionDTO? Session,
    List<RoomGuestStatusDTO> Guests,
    int GuestCount);

public record RoomGuestStatusDTO(
    int UserId,
    string Name,
    GameSessionDTO? Session);

public record RoomListItemDTO(
    Guid RoomId,
    string DisplayWord,
    string? Status,
    int? MistakesCount,
    int? MaxMistakes,
    string GuessedLetters,
    string WrongLetters);

public record RoomCreatedDTO(Guid RoomId, string Word);

public record CreatedRoomListItemDTO(
    Guid RoomId,
    string DisplayWord,
    int GuestCount,
    DateTime CreatedAtUtc);

public record RoomDeletionNoticeDTO(
    Guid Id,
    Guid RoomId,
    string Word,
    DateTime DeletedAtUtc,
    bool DeletedByAdmin);

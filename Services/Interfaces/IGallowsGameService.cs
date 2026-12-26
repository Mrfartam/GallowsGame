using GallowsGame.DTOs;

namespace GallowsGame.Services.Interfaces;

public interface IGallowsGameService
{
    Task<GuessResultDTO> GuessLetterAsync(int userId, Guid sessionId, char letter);
    Task<GameSessionDTO> GetSessionAsync(int userId, Guid sessionId);

    Task<DailyChallengeSessionDTO> GetOrCreateTodayDailySessionAsync(int userId);
    Task<DailyChallengeStatsDTO> GetDailyChallengeStatsAsync(Guid challengeId);

    Task<RoomCreatedDTO> CreateRoomAsync(int userId, CreateRoomDTO dto);
    Task<RoomDetailsDTO> JoinRoomAsync(int userId, Guid roomId);
    Task<RoomDetailsDTO> OpenRoomAsync(int userId, Guid roomId);
    Task<RoomDetailsDTO> GetRoomDetailsAsync(int userId, Guid roomId);
    Task<List<RoomListItemDTO>> GetMyRoomsAsync(int userId);
    Task<List<CreatedRoomListItemDTO>> GetCreatedRoomsAsync(int userId);
    Task<bool> RemoveRoomAsync(int userId, Guid roomId);

    Task<List<RoomDeletionNoticeDTO>> GetUnreadRoomDeletionNoticesAsync(int userId);
    Task AcknowledgeRoomDeletionNoticeAsync(int userId, Guid noticeId);
}

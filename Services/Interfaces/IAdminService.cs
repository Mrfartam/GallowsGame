using GallowsGame.DTOs;

namespace GallowsGame.Services.Interfaces;

public interface IAdminService
{
    Task<int> AddNewWordsToDBAsync(IEnumerable<string> words);
    Task SetUserRoleAsync(int userId, string role);
    Task SetUserBanStateAsync(int userId, string reason, bool ban);
    Task<PagedResult<UserAdminDTO>> GetUsersAsync(int page);
    Task<PagedResult<RoomAdminDTO>> GetRoomsAsync(int page);
    Task<AdminUserDetailsDTO> GetUserDetailsAsync(int userId);
    Task<AdminRoomDetailsDTO> GetRoomDetailsAsync(Guid roomId);
}

using System.Security.Claims;
using GallowsGame.DTOs;
using GallowsGame.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GallowsGame.Controllers;

[ApiController]
[Route("api/game")]
[Authorize]
public class GallowsGameController(IGallowsGameService service) : ControllerBase
{
    [HttpPost("sessions/{sessionId:guid}/guesses")]
    public async Task<IActionResult> GuessLetter(Guid sessionId, [FromBody] GuessLetterDTO dto)
    {
        var result = await service.GuessLetterAsync(GetCurrentUserId(), sessionId, dto.Letter);
        return Ok(result);
    }

    [HttpGet("sessions/{sessionId:guid}")]
    public async Task<IActionResult> GetSession(Guid sessionId)
    {
        return Ok(await service.GetSessionAsync(GetCurrentUserId(), sessionId));
    }

    [HttpPost("daily/session")]
    public async Task<IActionResult> GetOrCreateTodayDailySession()
    {
        return Ok(await service.GetOrCreateTodayDailySessionAsync(GetCurrentUserId()));
    }

    [HttpGet("daily/stats/{challengeId:guid}")]
    public async Task<IActionResult> GetDailyChallengeStats(Guid challengeId)
    {
        return Ok(await service.GetDailyChallengeStatsAsync(challengeId));
    }

    [HttpPost("rooms")]
    public async Task<IActionResult> CreateRoom([FromBody] CreateRoomDTO dto)
    {
        var room = await service.CreateRoomAsync(GetCurrentUserId(), dto);
        return CreatedAtAction(nameof(GetRoom), new { roomId = room.RoomId }, room);
    }

    // Opening an invite link calls this idempotent endpoint: the visitor is added as a guest
    // and receives their own resumable game session.
    [HttpPost("rooms/{roomId:guid}/join")]
    public async Task<IActionResult> JoinRoom(Guid roomId)
    {
        return Ok(await service.JoinRoomAsync(GetCurrentUserId(), roomId));
    }

    [HttpGet("rooms/{roomId:guid}")]
    public async Task<IActionResult> GetRoom(Guid roomId)
    {
        return Ok(await service.OpenRoomAsync(GetCurrentUserId(), roomId));
    }

    [HttpGet("rooms")]
    public async Task<IActionResult> GetMyRooms()
    {
        return Ok(await service.GetMyRoomsAsync(GetCurrentUserId()));
    }

    [HttpGet("rooms/created")]
    public async Task<IActionResult> GetCreatedRooms()
    {
        return Ok(await service.GetCreatedRoomsAsync(GetCurrentUserId()));
    }

    [HttpDelete("rooms/{roomId:guid}")]
    public async Task<IActionResult> RemoveRoom(Guid roomId)
    {
        var wordDeleted = await service.RemoveRoomAsync(GetCurrentUserId(), roomId);
        return Ok(new
        {
            Message = wordDeleted
                ? "Комната и её пользовательское слово удалены."
                : "Комната удалена. Слово сохранено, поскольку на него ещё есть ссылки.",
            WordDeleted = wordDeleted
        });
    }

    [HttpGet("room-deletion-notices")]
    public async Task<IActionResult> GetRoomDeletionNotices()
    {
        return Ok(await service.GetUnreadRoomDeletionNoticesAsync(GetCurrentUserId()));
    }

    [HttpPost("room-deletion-notices/{noticeId:guid}/acknowledge")]
    public async Task<IActionResult> AcknowledgeRoomDeletionNotice(Guid noticeId)
    {
        await service.AcknowledgeRoomDeletionNoticeAsync(GetCurrentUserId(), noticeId);
        return NoContent();
    }

    private int GetCurrentUserId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(value, out var userId))
            throw new UnauthorizedAccessException("Пользователь не авторизован.");
        return userId;
    }
}

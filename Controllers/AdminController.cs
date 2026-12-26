using System.Globalization;
using System.Security.Claims;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using GallowsGame.DTOs;
using GallowsGame.Infrastructure;
using GallowsGame.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GallowsGame.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Roles = "Admin")]
public class AdminController(IAdminService adminService, IGallowsGameService gameService) : ControllerBase
{
    [HttpPost("words")]
    [RequestSizeLimit(10_485_760)]
    public async Task<IActionResult> AddWords([FromForm] IFormFile file)
    {
        if (file is null || file.Length == 0)
            return BadRequest("CSV-файл не выбран или пуст.");

        var records = new List<WordDTO>();
        var configuration = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            BadDataFound = null,
            HeaderValidated = null,
            MissingFieldFound = null
        };

        try
        {
            using var stream = file.OpenReadStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            using var csv = new CsvReader(reader, configuration);
            await foreach (var record in csv.GetRecordsAsync<WordDTO>())
                records.Add(record);
        }
        catch (CsvHelperException)
        {
            throw new RequestValidationException("Не удалось разобрать CSV. Проверьте заголовок Word и содержимое файла.");
        }

        var addedCount = await adminService.AddNewWordsToDBAsync(records.Select(r => r.Word));
        return Ok(new { Message = "Импорт слов завершён.", AddedCount = addedCount, ReadCount = records.Count });
    }

    [HttpPut("users/{userId:int}/role")]
    public async Task<IActionResult> SetUserRole(int userId, [FromBody] SetRoleDTO dto)
    {
        await adminService.SetUserRoleAsync(userId, dto.Role);
        return Ok(new { Message = "Роль пользователя обновлена." });
    }

    [HttpPut("users/{userId:int}/ban")]
    public async Task<IActionResult> SetUserBanState(int userId, [FromBody] BanDTO dto)
    {
        await adminService.SetUserBanStateAsync(userId, dto.ReasonForBan, dto.IsBanned);
        return Ok(new { Message = dto.IsBanned ? "Пользователь заблокирован." : "Пользователь разблокирован." });
    }

    [HttpGet("users")]
    public async Task<IActionResult> GetUsers([FromQuery] int page = 1)
    {
        return Ok(await adminService.GetUsersAsync(page));
    }

    [HttpGet("rooms")]
    public async Task<IActionResult> GetRooms([FromQuery] int page = 1)
    {
        return Ok(await adminService.GetRoomsAsync(page));
    }

    [HttpGet("users/{userId:int}")]
    public async Task<IActionResult> GetUserDetails(int userId)
    {
        return Ok(await adminService.GetUserDetailsAsync(userId));
    }

    [HttpGet("rooms/{roomId:guid}")]
    public async Task<IActionResult> GetRoomDetails(Guid roomId)
    {
        return Ok(await adminService.GetRoomDetailsAsync(roomId));
    }

    [HttpDelete("rooms/{roomId:guid}")]
    public async Task<IActionResult> DeleteRoom(Guid roomId)
    {
        await gameService.RemoveRoomAsync(GetCurrentUserId(), roomId);
        return Ok(new { Message = "Комната удалена. Участники получат уведомление." });
    }

    private int GetCurrentUserId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(value, out var userId))
            throw new UnauthorizedAccessException("Пользователь не авторизован.");
        return userId;
    }
}

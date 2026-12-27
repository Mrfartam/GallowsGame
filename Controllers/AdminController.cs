using System.Globalization;
using System.Security.Claims;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using GallowsGame.DTOs;
using GallowsGame.Infrastructure;
using GallowsGame.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace GallowsGame.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Roles = "Admin")]
public class AdminController(IAdminService adminService, IGallowsGameService gameService) : ControllerBase
{
    [HttpPost("words")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10_485_760)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10_485_760)]
    public async Task<IActionResult> AddWords([FromForm] IFormFile? file)
    {
        const long maxFileSize = 10_485_760;
        if (file is null || file.Length == 0)
            throw new RequestValidationException("CSV-файл не выбран или пуст.");

        if (file.Length > maxFileSize)
            throw new RequestValidationException("Размер CSV-файла не должен превышать 10 МБ.");

        if (!string.Equals(Path.GetExtension(file.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
            throw new RequestValidationException("Нужно загрузить файл с расширением .csv.");

        var records = new List<WordDTO>();
        var configuration = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = true,
            TrimOptions = TrimOptions.Trim,
            DetectColumnCountChanges = true,
            HeaderValidated = null,
            MissingFieldFound = null
        };

        try
        {
            using var stream = file.OpenReadStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            using var csv = new CsvReader(reader, configuration);

            if (!await csv.ReadAsync())
                throw new RequestValidationException("CSV не содержит заголовок. Первая строка должна быть: Word");

            csv.ReadHeader();
            var headers = csv.HeaderRecord ?? Array.Empty<string>();
            if (headers.Length != 1 || !string.Equals(headers[0].Trim(), "Word", StringComparison.Ordinal))
                throw new RequestValidationException("Неверный формат CSV. Нужен ровно один столбец с заголовком Word.");

            while (await csv.ReadAsync())
            {
                var word = csv.GetField(0);
                if (!string.IsNullOrWhiteSpace(word))
                    records.Add(new WordDTO(word.Trim()));
            }
        }
        catch (CsvHelperException)
        {
            throw new RequestValidationException("Не удалось разобрать CSV. Используйте UTF-8 и проверьте кавычки/разделители.");
        }

        if (records.Count == 0)
            throw new RequestValidationException("В CSV нет слов для импорта. Добавьте строки после заголовка Word.");

        var addedCount = await adminService.AddNewWordsToDBAsync(records.Select(r => r.Word));
        return Ok(new
        {
            Message = "Импорт слов завершён.",
            ReadCount = records.Count,
            AddedCount = addedCount,
            SkippedCount = records.Count - addedCount
        });
    }

    [HttpPut("users/{userId:int}/role")]
    public async Task<IActionResult> SetUserRole(int userId, [FromBody] SetRoleDTO dto)
    {
        var curUserId = GetCurrentUserId();
        if (curUserId == userId)
            return BadRequest(new
            {
                Message = "Вы не можете изменить собственную роль."
            });

        await adminService.SetUserRoleAsync(userId, dto.Role);
        return Ok(new { Message = "Роль пользователя обновлена." });
    }

    [HttpPut("users/{userId:int}/ban")]
    public async Task<IActionResult> SetUserBanState(int userId, [FromBody] BanDTO dto)
    {
        var curUserId = GetCurrentUserId();
        if (curUserId == userId)
            return BadRequest(new
            {
                Message = "Вы не можете заблокировать самого себя."
            });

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
        var wordDeleted = await gameService.RemoveRoomAsync(GetCurrentUserId(), roomId);
        return Ok(new
        {
            Message = wordDeleted
                ? "Комната и принадлежащее ей пользовательское слово удалены. Участники получат уведомление."
                : "Комната удалена. Слово оставлено, поскольку на него ещё ссылаются другие записи. Участники получат уведомление.",
            WordDeleted = wordDeleted
        });
    }

    private int GetCurrentUserId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(value, out var userId))
            throw new UnauthorizedAccessException("Пользователь не авторизован.");
        return userId;
    }
}

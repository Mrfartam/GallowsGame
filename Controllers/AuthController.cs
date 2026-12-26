using System.Security.Claims;
using System.Text;
using GallowsGame.DBInfrastructure;
using GallowsGame.DTOs;
using GallowsGame.Infrastructure;
using GallowsGame.Models;
using GallowsGame.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GallowsGame.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(GallowsGameDBContext db, IAuthService authService) : ControllerBase
{
    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<UserDTO>> GetCurrentUser()
    {
        var userId = GetCurrentUserId();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
            return Unauthorized();

        return Ok(ToUserDto(user));
    }

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] UserRegisterDTO dto)
    {
        var normalizedName = UsernameRules.NormalizeAndValidate(dto.Name);
        ValidatePassword(dto.Password);

        if (await db.Users.AnyAsync(u => u.NormalizedName == normalizedName))
            return Conflict("Пользователь с таким именем уже существует.");

        var now = DateTime.UtcNow;
        var user = new User
        {
            Name = dto.Name,
            NormalizedName = normalizedName,
            PasswordHash = authService.HashPassword(dto.Password),
            Role = "User",
            IsBanned = false,
            // Registration is not a login; the streak starts on the first successful login.
            DayOfStreak = 0,
            LastEntry = now
        };

        db.Users.Add(user);
        await db.SaveChangesAsync();
        return Ok(new { Message = "Регистрация успешна.", User = ToUserDto(user) });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] UserLoginDTO dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name) || string.IsNullOrEmpty(dto.Password)
            || Encoding.UTF8.GetByteCount(dto.Password) > 72)
            return Unauthorized("Неверное имя пользователя или пароль.");

        // Registration validates the new username format. Login still normalizes without
        // re-validating so accounts created before the stricter rules can continue to sign in.
        var normalizedName = dto.Name.ToUpperInvariant();

        var user = await db.Users.FirstOrDefaultAsync(u => u.NormalizedName == normalizedName);
        if (user is null || !authService.VerifyPassword(dto.Password, user.PasswordHash))
            return Unauthorized("Неверное имя пользователя или пароль.");

        if (user.IsBanned)
            return StatusCode(StatusCodes.Status403Forbidden, new { Message = "Аккаунт заблокирован.", Reason = user.ReasonForBan });

        UpdateStreak(user, DateTime.UtcNow);
        await db.SaveChangesAsync();

        var token = authService.GenerateToken(user);
        return Ok(new AuthResponseDTO(token, ToUserDto(user)));
    }

    private int GetCurrentUserId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(value, out var id))
            throw new UnauthorizedAccessException("Пользователь не авторизован.");
        return id;
    }

    private static void ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 8 || Encoding.UTF8.GetByteCount(password) > 72)
            throw new RequestValidationException("Пароль должен содержать не менее 8 символов и не более 72 байт в UTF-8.");
    }

    private static void UpdateStreak(User user, DateTime nowUtc)
    {
        var today = DateOnly.FromDateTime(nowUtc);
        var lastDay = DateOnly.FromDateTime(DateTime.SpecifyKind(user.LastEntry, DateTimeKind.Utc));

        if (user.DayOfStreak <= 0)
            user.DayOfStreak = 1;
        else if (lastDay == today)
        {
            // Multiple logins on the same UTC date do not increase the streak.
        }
        else if (lastDay == today.AddDays(-1))
            user.DayOfStreak++;
        else
            user.DayOfStreak = 1;

        user.LastEntry = nowUtc;
    }

    private static UserDTO ToUserDto(User user) => new(
        user.Id, user.Name, user.Role, user.IsBanned, user.DayOfStreak, user.LastEntry);
}

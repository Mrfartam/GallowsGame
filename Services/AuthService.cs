using GallowsGame.Models;
using GallowsGame.Services.Interfaces;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace GallowsGame.Services;

public class AuthService(IConfiguration configuration) : IAuthService
{
    public string HashPassword(string password) => BCrypt.Net.BCrypt.HashPassword(password);

    public bool VerifyPassword(string password, string hashedPassword) =>
        BCrypt.Net.BCrypt.Verify(password, hashedPassword);

    public string GenerateToken(User user)
    {
        var settings = configuration.GetSection("JwtSettings");
        var secret = settings["Secret"];
        if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
            throw new InvalidOperationException("JWT Secret должен содержать не менее 32 байт.");

        var issuer = settings["Issuer"] ?? throw new InvalidOperationException("JwtSettings:Issuer не настроен.");
        var audience = settings["Audience"] ?? throw new InvalidOperationException("JwtSettings:Audience не настроен.");
        if (!int.TryParse(settings["ExpiryInMinutes"], out var expiryMinutes) || expiryMinutes <= 0)
            throw new InvalidOperationException("JwtSettings:ExpiryInMinutes имеет неверное значение.");

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Name),
            new Claim(ClaimTypes.Role, user.Role)
        };

        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: now,
            expires: now.AddMinutes(expiryMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

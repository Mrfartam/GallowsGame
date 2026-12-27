using System.Security.Claims;
using GallowsGame.DBInfrastructure;
using GallowsGame.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GallowsGame.Middleware;

public sealed class RefreshUserClaimsMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, GallowsGameDBContext db)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var identity = context.User.Identity as ClaimsIdentity;
            var idValue = context.User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (identity is null || !int.TryParse(idValue, out var userId))
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity());
            }
            else
            {
                var user = await db.Users
                    .FirstOrDefaultAsync(u => u.Id == userId, context.RequestAborted);

                if (user is not null && user.IsBanned && context.Request.Path.StartsWithSegments("/api"))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.ContentType = "application/problem+json";
                    await context.Response.WriteAsJsonAsync(new
                    {
                        title = "Аккаунт заблокирован",
                        detail = string.IsNullOrWhiteSpace(user.ReasonForBan)
                            ? "Доступ к аккаунту ограничен администрацией."
                            : user.ReasonForBan,
                        isBanned = true
                    }, context.RequestAborted);
                    return;
                }
                else if (user is null)
                {
                    context.User = new ClaimsPrincipal(new ClaimsIdentity());
                }
                else
                {
                    if (context.Request.Path.StartsWithSegments("/api"))
                    {
                        var streakUpdate = StreakTracker.UpdateIfNeeded(user, DateTime.UtcNow);
                        if (streakUpdate.Updated)
                        {
                            await db.SaveChangesAsync(context.RequestAborted);
                            context.Response.Headers["X-Streak-Updated"] = "true";
                            context.Response.Headers["X-Streak-Previous"] = streakUpdate.PreviousStreak.ToString();
                            context.Response.Headers["X-Streak-Current"] = streakUpdate.CurrentStreak.ToString();
                        }
                    }

                    foreach (var claim in identity.FindAll(ClaimTypes.Role).ToList())
                        identity.RemoveClaim(claim);
                    foreach (var claim in identity.FindAll(ClaimTypes.Name).ToList())
                        identity.RemoveClaim(claim);

                    identity.AddClaim(new Claim(ClaimTypes.Name, user.Name));
                    identity.AddClaim(new Claim(ClaimTypes.Role, user.Role));
                    context.User = new ClaimsPrincipal(identity);
                }
            }
        }

        await next(context);
    }
}

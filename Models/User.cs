using System.ComponentModel.DataAnnotations;

namespace GallowsGame.Models;

public class User
{
    public int Id { get; set; }

    [Required]
    public string Name { get; set; } = string.Empty;

    // Upper-invariant copy used for case-insensitive lookup and uniqueness.
    [Required]
    public string NormalizedName { get; set; } = string.Empty;

    [Required]
    public string PasswordHash { get; set; } = string.Empty;

    // Supported roles: User, Admin. A ban is represented independently by IsBanned.
    [Required]
    public string Role { get; set; } = "User";

    public bool IsBanned { get; set; }
    public string ReasonForBan { get; set; } = string.Empty;
    public int DayOfStreak { get; set; }
    public DateTime LastEntry { get; set; } = DateTime.UtcNow;

    public virtual List<Room> CreatedRooms { get; set; } = new();
    public virtual List<Room> GuestRooms { get; set; } = new();
}

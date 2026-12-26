using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GallowsGame.Models;

public class Room
{
    public Guid Id { get; set; }
    public int CreatorId { get; set; }

    [Required]
    public Guid WordId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [ForeignKey(nameof(CreatorId))]
    [InverseProperty(nameof(User.CreatedRooms))]
    public virtual User Creator { get; set; } = null!;

    public virtual Word Word { get; set; } = null!;

    [InverseProperty(nameof(User.GuestRooms))]
    public virtual List<User> Guests { get; set; } = new();

    public virtual List<GameSession> Sessions { get; set; } = new();
}

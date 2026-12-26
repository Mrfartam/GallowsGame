using System.ComponentModel.DataAnnotations;

namespace GallowsGame.Models;

public class DailyChallenge
{
    public Guid Id { get; set; }

    [Required]
    public DateOnly Date { get; set; }

    public Guid WordId { get; set; }
    public virtual Word Word { get; set; } = null!;
    public virtual List<GameSession> Sessions { get; set; } = new();
}

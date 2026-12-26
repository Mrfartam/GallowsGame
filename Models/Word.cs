using System.ComponentModel.DataAnnotations;

namespace GallowsGame.Models;

public class Word
{
    public Guid Id { get; set; }

    [Required]
    public string StringWord { get; set; } = string.Empty;

    public bool WasInDailyChallenge { get; set; }
    public bool IsCustomWord { get; set; }
}

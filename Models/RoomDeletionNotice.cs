namespace GallowsGame.Models;

public class RoomDeletionNotice
{
    public Guid Id { get; set; }
    public int UserId { get; set; }
    // Intentionally no Room FK: the notice must survive room deletion.
    public Guid RoomId { get; set; }
    public string Word { get; set; } = string.Empty;
    public DateTime DeletedAtUtc { get; set; } = DateTime.UtcNow;
    public bool DeletedByAdmin { get; set; }
    public DateTime? AcknowledgedAtUtc { get; set; }

    public virtual User User { get; set; } = null!;
}

using GallowsGame.Models;
using Microsoft.EntityFrameworkCore;

namespace GallowsGame.DBInfrastructure;

public class GallowsGameDBContext : DbContext
{
    public GallowsGameDBContext(DbContextOptions<GallowsGameDBContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Word> Words => Set<Word>();
    public DbSet<DailyChallenge> Challenges => Set<DailyChallenge>();
    public DbSet<GameSession> GameSessions => Set<GameSession>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<RoomDeletionNotice> RoomDeletionNotices => Set<RoomDeletionNotice>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(u => u.Name).IsRequired();
            entity.Property(u => u.NormalizedName).IsRequired();
            entity.Property(u => u.Role).IsRequired();
            entity.Property(u => u.IsBanned).HasDefaultValue(false);
            entity.HasIndex(u => u.NormalizedName).IsUnique();
        });

        modelBuilder.Entity<DailyChallenge>(entity =>
        {
            entity.HasIndex(d => d.Date).IsUnique();
            entity.HasOne(d => d.Word)
                .WithMany()
                .HasForeignKey(d => d.WordId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Room>(entity =>
        {
            entity.Property(r => r.CreatedAtUtc).HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.HasOne(r => r.Creator)
                .WithMany(u => u.CreatedRooms)
                .HasForeignKey(r => r.CreatorId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.Word)
                .WithMany()
                .HasForeignKey(r => r.WordId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(r => r.Guests)
                .WithMany(u => u.GuestRooms);
        });

        modelBuilder.Entity<GameSession>(entity =>
        {
            entity.HasIndex(s => new { s.UserId, s.DailyChallengeId }).IsUnique();
            entity.HasIndex(s => new { s.RoomId, s.UserId }).IsUnique();
            entity.HasIndex(s => s.DailyChallengeId);
            entity.HasIndex(s => s.RoomId);
            entity.HasIndex(s => s.WordId);

            entity.HasOne(s => s.User)
                .WithMany()
                .HasForeignKey(s => s.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(s => s.Word)
                .WithMany()
                .HasForeignKey(s => s.WordId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(s => s.DailyChallenge)
                .WithMany(d => d.Sessions)
                .HasForeignKey(s => s.DailyChallengeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(s => s.Room)
                .WithMany(r => r.Sessions)
                .HasForeignKey(s => s.RoomId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(s => s.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.HasIndex(m => new { m.ProcessedAtUtc, m.NextAttemptAtUtc, m.CreatedAtUtc });
            entity.HasIndex(m => new { m.MessageKey, m.AggregateVersion });
            entity.Property(m => m.AggregateVersion).HasDefaultValue(0L);
            entity.Property(m => m.IsTombstone).HasDefaultValue(false);
            entity.Property(m => m.Topic).IsRequired();
            entity.Property(m => m.MessageKey).IsRequired();
            entity.Property(m => m.Payload);
        });

        modelBuilder.Entity<RoomDeletionNotice>(entity =>
        {
            entity.HasIndex(n => new { n.UserId, n.AcknowledgedAtUtc, n.DeletedAtUtc });
            entity.HasOne(n => n.User)
                .WithMany()
                .HasForeignKey(n => n.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}

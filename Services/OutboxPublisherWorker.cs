using Confluent.Kafka;
using GallowsGame.DBInfrastructure;
using Microsoft.EntityFrameworkCore;

namespace GallowsGame.Services;

/// <summary>
/// Publishes committed database outbox records to Kafka. PostgreSQL remains the source of truth;
/// the compacted Kafka topic stores the latest snapshot per session key.
/// </summary>
public sealed class OutboxPublisherWorker(
    IServiceScopeFactory scopeFactory,
    IProducer<string, string> producer,
    ILogger<OutboxPublisherWorker> logger) : BackgroundService
{
    private const int BatchSize = 25;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processedAny = await PublishBatchAsync(stoppingToken);
                if (!processedAny)
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Ошибка фоновой публикации Outbox в Kafka.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task<bool> PublishBatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GallowsGameDBContext>();
        var now = DateTime.UtcNow;
        var messages = await db.OutboxMessages
            .Where(m => m.ProcessedAtUtc == null && m.NextAttemptAtUtc <= now)
            .OrderBy(m => m.CreatedAtUtc)
            .ThenBy(m => m.AggregateVersion)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        if (messages.Count == 0)
            return false;

        foreach (var item in messages)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A delayed older snapshot must never overwrite a newer value in the compacted topic.
            var latestVersion = await db.OutboxMessages
                .Where(m => m.MessageKey == item.MessageKey)
                .MaxAsync(m => (long?)m.AggregateVersion, cancellationToken) ?? item.AggregateVersion;
            if (item.AggregateVersion < latestVersion)
            {
                item.ProcessedAtUtc = DateTime.UtcNow;
                continue;
            }

            try
            {
                await producer.ProduceAsync(item.Topic,
                    new Message<string, string> { Key = item.MessageKey, Value = item.IsTombstone ? null! : item.Payload ?? string.Empty },
                    cancellationToken);
                item.ProcessedAtUtc = DateTime.UtcNow;
                item.LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                item.Attempts++;
                var delaySeconds = Math.Min(300, Math.Pow(2, Math.Min(item.Attempts, 8)));
                item.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(delaySeconds);
                item.LastError = ex.Message.Length <= 2000 ? ex.Message : ex.Message[..2000];
                logger.LogWarning(ex, "Не удалось отправить Outbox {OutboxId}; повтор через {DelaySeconds} сек.",
                    item.Id, delaySeconds);
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        // Keep the operational outbox bounded; the compacted Kafka topic is the long-lived snapshot store.
        var cleanupBefore = DateTime.UtcNow.AddDays(-14);
        await db.OutboxMessages
            .Where(m => m.ProcessedAtUtc != null && m.ProcessedAtUtc < cleanupBefore)
            .ExecuteDeleteAsync(cancellationToken);

        return true;
    }
}

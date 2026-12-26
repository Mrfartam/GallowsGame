using Confluent.Kafka;
using GallowsGame.DBInfrastructure;
using GallowsGame.Models;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace GallowsGame.Services;

public class SessionProjectionWorker: BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SessionProjectionWorker> _logger;

    public SessionProjectionWorker(IConfiguration configuration, IServiceScopeFactory scopeFactory, ILogger<SessionProjectionWorker> logger)
    {
        _configuration = configuration;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var config = new ConsumerConfig
        {
            BootstrapServers = _configuration["Kafka:BootstrapServers"],
            GroupId = "gallows-session-projection-v1",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        };

        var topic = _configuration["Kafka:SessionStateTopic"] ?? "hangman-session-state";

        using var consumer = new ConsumerBuilder<string, string>(config).Build();

        consumer.Subscribe(topic);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var message = consumer.Consume(stoppingToken);
                var session = JsonSerializer.Deserialize<GameSession>(message.Message.Value);

                if (session == null)
                    continue;

                await using var scope = _scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<GallowsGameDBContext>();

                var existing = await db.GameSessions.FirstOrDefaultAsync(gs => gs.Id == session.Id, stoppingToken);

                if (existing == null)
                    db.GameSessions.Add(session);
                else if (session.Version >= existing.Version)
                    db.Entry(existing).CurrentValues.SetValues(session);

                await db.SaveChangesAsync(stoppingToken);

                consumer.Commit(message);
            }
        }
        catch (OperationCanceledException)
        {

        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Ошибка при обработке сообщений Kafka");
            
            throw;
        }
        finally
        {
            consumer.Close();
        }
    }
}

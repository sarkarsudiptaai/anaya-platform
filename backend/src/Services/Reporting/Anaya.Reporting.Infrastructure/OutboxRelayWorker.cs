using System.Text;
using Anaya.Shared.Kernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using RabbitMQ.Client;

namespace Anaya.Reporting.Infrastructure;

/// <summary>
/// Publishes PENDING outbox rows from the Mongo <c>outbox_events</c>
/// collection to RabbitMQ exchange "anaya.events" (routing key = event type).
/// Runs every 5 seconds, oldest first, up to 50 rows per pass. A failed publish
/// stays PENDING. The worker never crashes the API: if RabbitMQ is unreachable
/// it logs a warning and retries on the next pass. All tenants are published —
/// there is no EF query filter in Mongo to bypass.
/// </summary>
public sealed class OutboxRelayWorker : BackgroundService
{
    private const string Exchange = "anaya.events";
    private const int BatchSize = 50;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private readonly IServiceProvider _services;
    private readonly IConfiguration _config;
    private readonly ILogger<OutboxRelayWorker> _logger;
    private IConnection? _connection;
    private IModel? _channel;

    public OutboxRelayWorker(IServiceProvider services, IConfiguration config, ILogger<OutboxRelayWorker> logger)
    {
        _services = services;
        _config = config;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PublishPendingBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Never crash the API: log and retry on the next pass.
                _logger.LogWarning(ex, "Outbox relay pass failed; will retry.");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task PublishPendingBatchAsync(CancellationToken ct)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();

        var pending = await db.OutboxEvents
            .Find(e => e.Status == "PENDING")
            .SortBy(e => e.OccurredAt)
            .Limit(BatchSize)
            .ToListAsync(ct);

        if (pending.Count == 0)
        {
            return;
        }

        if (!TryEnsureChannel())
        {
            return;
        }

        foreach (var evt in pending)
        {
            try
            {
                var properties = _channel!.CreateBasicProperties();
                properties.Persistent = true;
                var body = Encoding.UTF8.GetBytes(evt.Payload);
                _channel.BasicPublish(Exchange, evt.EventType, properties, body);
                evt.Status = "PUBLISHED";
                evt.PublishedAt = DateTimeOffset.UtcNow;
            }
            catch (Exception ex)
            {
                // Leave PENDING for a later pass.
                _logger.LogWarning(ex, "Failed to publish outbox event {EventId} ({EventType}); leaving PENDING.",
                    evt.Id, evt.EventType);
            }
        }

        var published = pending.Where(e => e.Status == "PUBLISHED").ToList();
        foreach (var evt in published)
        {
            var update = Builders<OutboxEvent>.Update
                .Set(e => e.Status, "PUBLISHED")
                .Set(e => e.PublishedAt, evt.PublishedAt);
            await db.OutboxEvents.UpdateOneAsync(e => e.Id == evt.Id, update, cancellationToken: ct);
        }
    }

    private bool TryEnsureChannel()
    {
        if (_channel is { IsOpen: true })
        {
            return true;
        }

        try
        {
            var factory = new ConnectionFactory
            {
                HostName = _config["RabbitMQ:Host"] ?? "localhost",
                UserName = _config["RabbitMQ:Username"] ?? "guest",
                Password = _config["RabbitMQ:Password"] ?? "guest",
            };
            _connection = factory.CreateConnection();
            _channel = _connection.CreateModel();
            _channel.ExchangeDeclare(Exchange, ExchangeType.Topic, durable: true);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "RabbitMQ is unreachable; outbox publishing will keep retrying.");
            return false;
        }
    }

    public override void Dispose()
    {
        _channel?.Dispose();
        _connection?.Dispose();
        base.Dispose();
    }
}

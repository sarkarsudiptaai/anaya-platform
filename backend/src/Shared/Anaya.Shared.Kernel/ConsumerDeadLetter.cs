using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Anaya.Shared.Kernel;

/// <summary>
/// Slice 14 (S-E12.1): consumer dead-lettering for every RabbitMQ consumer
/// worker. Replaces nack-requeue-forever (a poison message blocked its queue
/// and hot-looped). Shape per consumer queue Q:
///   Q        durable, dead-letters to Q.dlq
///   Q.retry  durable, 30s TTL, dead-letters back to Q (delayed retry —
///            a missing-dependency leg still gets its later chance)
///   Q.dlq    durable quarantine; replay = republish from Q.dlq to Q
///            (RabbitMQ management / shovel) after the cause is fixed —
///            handlers are inbox-idempotent, so replay is safe.
/// A failed delivery is republished to Q.retry with an incremented
/// x-anaya-retry-count header and the original acked; once the retry budget
/// (default 5) is spent it is nacked without requeue and lands in Q.dlq.
/// Existing queues declared without these arguments must be deleted once
/// before restart (RabbitMQ refuses inequivalent redeclare) — see
/// INTEGRATION_EXIT_CHECK Slice 14 addendum.
/// </summary>
public static class ConsumerDeadLetter
{
    public const string RetryCountHeader = "x-anaya-retry-count";
    public const int DefaultMaxRetries = 5;
    public const int RetryDelayMs = 30_000;

    public static string RetryQueue(string queue) => queue + ".retry";
    public static string DeadLetterQueue(string queue) => queue + ".dlq";

    /// <summary>Pure retry-budget decision (harness/testable without RabbitMQ).</summary>
    public static bool ShouldRetry(long retryCount, int maxRetries = DefaultMaxRetries)
        => retryCount < maxRetries;

    public static void DeclareConsumerQueue(IModel channel, string queue)
    {
        channel.QueueDeclare(DeadLetterQueue(queue), durable: true,
            exclusive: false, autoDelete: false);
        channel.QueueDeclare(RetryQueue(queue), durable: true,
            exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object>
            {
                ["x-message-ttl"] = RetryDelayMs,
                ["x-dead-letter-exchange"] = "",
                ["x-dead-letter-routing-key"] = queue,
            });
        channel.QueueDeclare(queue, durable: true, exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object>
            {
                ["x-dead-letter-exchange"] = "",
                ["x-dead-letter-routing-key"] = DeadLetterQueue(queue),
            });
    }

    /// <summary>Reads the retry count header (long/int/byte[] tolerant).</summary>
    public static long RetryCountOf(BasicDeliverEventArgs args)
    {
        if (args.BasicProperties?.Headers is not { } headers
            || !headers.TryGetValue(RetryCountHeader, out var raw))
            return 0;
        return raw switch
        {
            long l => l,
            int i => i,
            byte[] b when long.TryParse(System.Text.Encoding.UTF8.GetString(b), out var p) => p,
            _ => 0,
        };
    }

    /// <summary>
    /// Failure path for a delivery: delayed retry within budget, else
    /// dead-letter quarantine. Never requeue-forever, never silent drop.
    /// </summary>
    public static void NackOrDeadLetter(IModel channel,
        BasicDeliverEventArgs args, string queue,
        int maxRetries = DefaultMaxRetries)
    {
        var count = RetryCountOf(args);
        if (!ShouldRetry(count, maxRetries))
        {
            channel.BasicNack(args.DeliveryTag, multiple: false, requeue: false);
            return;
        }
        var props = channel.CreateBasicProperties();
        props.Persistent = true;
        props.Headers = new Dictionary<string, object>(
            args.BasicProperties?.Headers ?? new Dictionary<string, object>())
        {
            [RetryCountHeader] = count + 1,
        };
        if (args.BasicProperties?.ContentType is { } ct) props.ContentType = ct;
        channel.BasicPublish(exchange: "", routingKey: RetryQueue(queue),
            basicProperties: props, body: args.Body);
        channel.BasicAck(args.DeliveryTag, multiple: false);
    }
}

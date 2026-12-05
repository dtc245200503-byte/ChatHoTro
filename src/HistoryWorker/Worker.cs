using HistoryWorker.Services;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace HistoryWorker;

public sealed class Worker(
    ILogger<Worker> logger,
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var rabbitOptions = options.Value;
        var connectionFactory = new ConnectionFactory
        {
            HostName = rabbitOptions.HostName,
            Port = rabbitOptions.Port,
            UserName = rabbitOptions.UserName,
            Password = rabbitOptions.Password,
            AutomaticRecoveryEnabled = false
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            IConnection? connection = null;
            IChannel? channel = null;

            try
            {
                connection = await connectionFactory.CreateConnectionAsync(stoppingToken);
                channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await channel.ExchangeDeclareAsync(
                    exchange: rabbitOptions.ExchangeName,
                    type: ExchangeType.Topic,
                    durable: true,
                    autoDelete: false,
                    arguments: null,
                    cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync(
                    queue: rabbitOptions.QueueName,
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: null,
                    cancellationToken: stoppingToken);
                await channel.QueueBindAsync(
                    queue: rabbitOptions.QueueName,
                    exchange: rabbitOptions.ExchangeName,
                    routingKey: rabbitOptions.MessageSentRoutingKey,
                    cancellationToken: stoppingToken);
                await channel.QueueBindAsync(
                    queue: rabbitOptions.QueueName,
                    exchange: rabbitOptions.ExchangeName,
                    routingKey: rabbitOptions.ConversationClosedRoutingKey,
                    cancellationToken: stoppingToken);
                await channel.BasicQosAsync(
                    prefetchSize: 0,
                    prefetchCount: 1,
                    global: false,
                    cancellationToken: stoppingToken);

                var shutdownSignal = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                connection.ConnectionShutdownAsync += (_, _) =>
                {
                    shutdownSignal.TrySetResult(true);
                    return Task.CompletedTask;
                };
                channel.ChannelShutdownAsync += (_, _) =>
                {
                    shutdownSignal.TrySetResult(true);
                    return Task.CompletedTask;
                };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, delivery) =>
                    HandleDeliveryAsync(channel, delivery, rabbitOptions, stoppingToken);
                await channel.BasicConsumeAsync(
                    queue: rabbitOptions.QueueName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                logger.LogInformation(
                    "Consuming RabbitMQ queue {QueueName} from {HostName}:{Port}",
                    rabbitOptions.QueueName,
                    rabbitOptions.HostName,
                    rabbitOptions.Port);
                await shutdownSignal.Task.WaitAsync(stoppingToken);
                logger.LogWarning("RabbitMQ connection or channel closed; reconnecting");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "RabbitMQ consumer failed; reconnecting");
            }
            finally
            {
                await DisposeRabbitResourceAsync(channel, "channel");
                await DisposeRabbitResourceAsync(connection, "connection");
            }

            if (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleDeliveryAsync(
        IChannel channel,
        BasicDeliverEventArgs delivery,
        RabbitMqOptions rabbitOptions,
        CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var processor = scope.ServiceProvider.GetRequiredService<HistoryEventProcessor>();
            var processed = await processor.ProcessAsync(
                delivery.RoutingKey,
                delivery.Body,
                rabbitOptions,
                stoppingToken);

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
            if (!processed)
            {
                logger.LogInformation(
                    "Acknowledged duplicate RabbitMQ event {EventId}",
                    delivery.BasicProperties.MessageId);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation(
                "Stopping before acknowledging RabbitMQ delivery {DeliveryTag}; it will be redelivered",
                delivery.DeliveryTag);
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidDataException)
        {
            logger.LogWarning(
                exception,
                "Rejecting invalid RabbitMQ event with routing key {RoutingKey}",
                delivery.RoutingKey);
            await TryNackAsync(channel, delivery.DeliveryTag, requeue: false);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Failed to process RabbitMQ delivery {DeliveryTag}; requeueing",
                delivery.DeliveryTag);
            if (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }

                await TryNackAsync(channel, delivery.DeliveryTag, requeue: true);
            }
        }
    }

    private async Task TryNackAsync(IChannel channel, ulong deliveryTag, bool requeue)
    {
        try
        {
            await channel.BasicNackAsync(
                deliveryTag,
                multiple: false,
                requeue,
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Could not nack RabbitMQ delivery {DeliveryTag}; the broker will redeliver it if the channel closed",
                deliveryTag);
        }
    }

    private async Task DisposeRabbitResourceAsync(IAsyncDisposable? resource, string resourceName)
    {
        if (resource is null)
        {
            return;
        }

        try
        {
            await resource.DisposeAsync();
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not dispose RabbitMQ {ResourceName}", resourceName);
        }
    }
}

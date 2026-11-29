using System.Text.Json;
using Contracts;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace ChatApi.Services;

public sealed class RabbitMqPublisher : IRabbitMqPublisher, IAsyncDisposable
{
    private const string MessageSentRoutingKey = "message.sent";
    private const string ConversationClosedRoutingKey = "conversation.closed";
    private const int MaxAttempts = 3;

    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqPublisher> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;
    private IChannel? _channel;
    private bool _disposed;

    public RabbitMqPublisher(
        IOptions<RabbitMqOptions> options,
        ILogger<RabbitMqPublisher> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public Task<bool> PublishAsync(MessageSentEvent messageEvent, CancellationToken cancellationToken) =>
        PublishAsync(MessageSentRoutingKey, messageEvent, messageEvent.EventId, cancellationToken);

    public Task<bool> PublishAsync(ConversationClosedEvent closedEvent, CancellationToken cancellationToken) =>
        PublishAsync(ConversationClosedRoutingKey, closedEvent, closedEvent.EventId, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _gate.WaitAsync();
        try
        {
            if (_channel is not null)
            {
                await _channel.DisposeAsync();
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
            }
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private async Task<bool> PublishAsync<TEvent>(
        string routingKey,
        TEvent payload,
        Guid eventId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                await _gate.WaitAsync(cancellationToken);
                try
                {
                    await EnsureConnectedAsync(cancellationToken);
                    var body = JsonSerializer.SerializeToUtf8Bytes(payload);
                    var properties = new BasicProperties
                    {
                        ContentType = "application/json",
                        DeliveryMode = DeliveryModes.Persistent,
                        MessageId = eventId.ToString()
                    };

                    await _channel!.BasicPublishAsync(
                        _options.ExchangeName,
                        routingKey,
                        mandatory: false,
                        basicProperties: properties,
                        body: body,
                        cancellationToken: cancellationToken);
                }
                finally
                {
                    _gate.Release();
                }

                _logger.LogInformation(
                    "Published RabbitMQ event {EventId} using routing key {RoutingKey}",
                    eventId,
                    routingKey);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Could not publish RabbitMQ event {EventId} on attempt {Attempt}/{MaxAttempts}",
                    eventId,
                    attempt,
                    MaxAttempts);
                await ResetConnectionAsync(cancellationToken);

                if (attempt < MaxAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), cancellationToken);
                }
            }
        }

        _logger.LogError(
            "RabbitMQ event {EventId} was not published after {MaxAttempts} attempts; realtime/API processing will continue",
            eventId,
            MaxAttempts);
        return false;
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true } && _channel is { IsOpen: true })
        {
            return;
        }

        await DisposeConnectionAsync();

        var factory = new ConnectionFactory
        {
            HostName = _options.HostName,
            Port = _options.Port,
            UserName = _options.UserName,
            Password = _options.Password,
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
        };

        _connection = await factory.CreateConnectionAsync(cancellationToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await _channel.ExchangeDeclareAsync(
            exchange: _options.ExchangeName,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);
        await _channel.QueueDeclareAsync(
            queue: _options.QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);
        await _channel.QueueBindAsync(
            queue: _options.QueueName,
            exchange: _options.ExchangeName,
            routingKey: "#",
            cancellationToken: cancellationToken);

        _logger.LogInformation(
            "Connected to RabbitMQ at {HostName}:{Port}; exchange {ExchangeName} and queue {QueueName} are ready",
            _options.HostName,
            _options.Port,
            _options.ExchangeName,
            _options.QueueName);
    }

    private async Task ResetConnectionAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await DisposeConnectionAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task DisposeConnectionAsync()
    {
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
            _channel = null;
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }
    }
}

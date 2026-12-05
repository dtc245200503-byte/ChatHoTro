using HistoryWorker;
using HistoryWorker.Data;
using HistoryWorker.Services;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Connection string 'DefaultConnection' is required. Configure ConnectionStrings__DefaultConnection.");
}

builder.Services.AddDbContextFactory<HistoryDbContext>(options =>
    options.UseSqlServer(
        connectionString,
        sqlServer => sqlServer.EnableRetryOnFailure()));
builder.Services.AddScoped<HistoryEventProcessor>();
builder.Services
    .AddOptions<RabbitMqOptions>()
    .Bind(builder.Configuration.GetSection(RabbitMqOptions.SectionName))
    .Validate(options => !string.IsNullOrWhiteSpace(options.HostName), "RabbitMQ:HostName is required.")
    .Validate(options => options.Port is > 0 and <= 65535, "RabbitMQ:Port must be a valid TCP port.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.ExchangeName), "RabbitMQ:ExchangeName is required.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.QueueName), "RabbitMQ:QueueName is required.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.MessageSentRoutingKey),
        "RabbitMQ:MessageSentRoutingKey is required.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.ConversationClosedRoutingKey),
        "RabbitMQ:ConversationClosedRoutingKey is required.")
    .ValidateOnStart();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
await InitializeDatabaseAsync(host.Services);
await host.RunAsync();

static async Task InitializeDatabaseAsync(IServiceProvider services)
{
    const int maxAttempts = 20;
    var logger = services.GetRequiredService<ILogger<Program>>();

    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            var dbContextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<HistoryDbContext>>();
            await using var dbContext = await dbContextFactory.CreateDbContextAsync();
            await dbContext.Database.EnsureCreatedAsync();
            await dbContext.EnsureHistoryTablesAsync();
            logger.LogInformation("History database tables are ready");
            return;
        }
        catch (Exception exception) when (attempt < maxAttempts)
        {
            logger.LogWarning(
                exception,
                "Could not initialize the history database on attempt {Attempt}/{MaxAttempts}",
                attempt,
                maxAttempts);
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Could not initialize the history database after {maxAttempts} attempts.",
                exception);
        }
    }
}

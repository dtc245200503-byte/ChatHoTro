using Microsoft.EntityFrameworkCore;

namespace HistoryWorker.Data;

public sealed class HistoryDbContext(DbContextOptions<HistoryDbContext> options) : DbContext(options)
{
    public DbSet<ConversationHistory> ConversationHistories => Set<ConversationHistory>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ConversationHistory>(entity =>
        {
            entity.ToTable("ConversationHistories");
            entity.HasKey(history => history.ConversationId);
            entity.Property(history => history.OrderCode).HasMaxLength(64);
            entity.Property(history => history.Subject).HasMaxLength(200);
            entity.Property(history => history.Status).HasConversion<string>().HasMaxLength(16);
            entity.Property(history => history.LastMessage).HasMaxLength(4000);
            entity.HasIndex(history => history.OrderCode);
            entity.HasIndex(history => history.Status);
            entity.HasIndex(history => history.UpdatedAt);
        });

        modelBuilder.Entity<ProcessedEvent>(entity =>
        {
            entity.ToTable("ProcessedEvents");
            entity.HasKey(processedEvent => processedEvent.EventId);
            entity.Property(processedEvent => processedEvent.EventType).HasMaxLength(100).IsRequired();
            entity.Property(processedEvent => processedEvent.ProcessedAt).IsRequired();
        });

        base.OnModelCreating(modelBuilder);
    }

    public Task<int> EnsureHistoryTablesAsync(CancellationToken cancellationToken = default) =>
        Database.ExecuteSqlRawAsync(
            """
            IF OBJECT_ID(N'[ConversationHistories]', N'U') IS NULL
            BEGIN
                CREATE TABLE [ConversationHistories] (
                    [ConversationId] uniqueidentifier NOT NULL,
                    [OrderCode] nvarchar(64) NULL,
                    [Subject] nvarchar(200) NULL,
                    [Status] nvarchar(16) NOT NULL,
                    [MessageCount] int NOT NULL,
                    [LastMessage] nvarchar(4000) NULL,
                    [LastMessageAt] datetimeoffset NULL,
                    [CreatedAt] datetimeoffset NOT NULL,
                    [UpdatedAt] datetimeoffset NOT NULL,
                    [ClosedAt] datetimeoffset NULL,
                    CONSTRAINT [PK_ConversationHistories] PRIMARY KEY ([ConversationId])
                );
            END;

            IF OBJECT_ID(N'[ProcessedEvents]', N'U') IS NULL
            BEGIN
                CREATE TABLE [ProcessedEvents] (
                    [EventId] uniqueidentifier NOT NULL,
                    [EventType] nvarchar(100) NOT NULL,
                    [ProcessedAt] datetimeoffset NOT NULL,
                    CONSTRAINT [PK_ProcessedEvents] PRIMARY KEY ([EventId])
                );
            END;

            IF NOT EXISTS (
                SELECT 1 FROM sys.indexes
                WHERE [name] = N'IX_ConversationHistories_OrderCode'
                  AND [object_id] = OBJECT_ID(N'[ConversationHistories]'))
                CREATE INDEX [IX_ConversationHistories_OrderCode] ON [ConversationHistories] ([OrderCode]);

            IF NOT EXISTS (
                SELECT 1 FROM sys.indexes
                WHERE [name] = N'IX_ConversationHistories_Status'
                  AND [object_id] = OBJECT_ID(N'[ConversationHistories]'))
                CREATE INDEX [IX_ConversationHistories_Status] ON [ConversationHistories] ([Status]);

            IF NOT EXISTS (
                SELECT 1 FROM sys.indexes
                WHERE [name] = N'IX_ConversationHistories_UpdatedAt'
                  AND [object_id] = OBJECT_ID(N'[ConversationHistories]'))
                CREATE INDEX [IX_ConversationHistories_UpdatedAt] ON [ConversationHistories] ([UpdatedAt]);
            """,
            cancellationToken);
}

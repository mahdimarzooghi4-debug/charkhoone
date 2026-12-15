using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Charkhoone.Api.IntegrationTests;

// Global queue tests must not consume incomplete or concurrently changing fixtures
// from other integration classes. Use a uniquely named disposable PostgreSQL database.
internal sealed class IsolatedQueueDatabase : IAsyncDisposable
{
    private readonly string connectionString;
    public CharkhooneApiFactory Factory { get; }

    public IsolatedQueueDatabase(string baseConnectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            Database = $"charkhoone_queue_test_{Guid.NewGuid():N}",
            Pooling = false
        };
        connectionString = builder.ConnectionString;
        Factory = new CharkhooneApiFactory { ConnectionString = connectionString };
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(connectionString).Options);
        await db.Database.EnsureDeletedAsync();
    }
}

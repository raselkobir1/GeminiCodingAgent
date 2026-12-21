using Testcontainers.PostgreSql;

namespace GeminiCodingAgent.IntegrationTests.Infrastructure;

/// <summary>One PostgreSQL + pgvector container shared by all tests; each test class gets its own database.</summary>
public sealed class PostgresContainerFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();

    public string ConnectionStringFor(string database)
    {
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database };
        return builder.ConnectionString;
    }

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresContainerFixture>
{
    public const string Name = "postgres";
}

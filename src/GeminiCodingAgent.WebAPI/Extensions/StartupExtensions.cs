using GeminiCodingAgent.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GeminiCodingAgent.WebAPI.Extensions;

internal static partial class StartupExtensions
{
    /// <summary>Applies EF Core migrations at startup when Database:MigrateOnStartup is true (development default).</summary>
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        if (!app.Configuration.GetValue("Database:MigrateOnStartup", false))
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
    }

    /// <summary>The agent should run with normal user rights (spec §6.4.2, §16).</summary>
    public static void WarnIfPrivileged(this WebApplication app)
    {
        if (Environment.IsPrivilegedProcess)
        {
            LogPrivileged(app.Logger);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "The API is running as Administrator/root. Run it as a normal user so the coding agent cannot gain extra rights.")]
    private static partial void LogPrivileged(ILogger logger);
}

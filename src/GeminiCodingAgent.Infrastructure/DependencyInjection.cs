using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Interfaces.Processes;
using GeminiCodingAgent.Application.Interfaces.Security;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Infrastructure.Agent;
using GeminiCodingAgent.Infrastructure.AI.Fake;
using GeminiCodingAgent.Infrastructure.AI.Gemini;
using GeminiCodingAgent.Application.Features.Agent.Tools.Mcp;
using GeminiCodingAgent.Infrastructure.FileSystem;
using GeminiCodingAgent.Infrastructure.Knowledge;
using GeminiCodingAgent.Application.Interfaces.Knowledge;
using GeminiCodingAgent.Infrastructure.Mcp;
using GeminiCodingAgent.Infrastructure.Options;
using GeminiCodingAgent.Infrastructure.Persistence;
using GeminiCodingAgent.Infrastructure.Processes;
using GeminiCodingAgent.Infrastructure.Repositories;
using GeminiCodingAgent.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace GeminiCodingAgent.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AIOptions>(configuration.GetSection(AIOptions.SectionName));
        services.Configure<GeminiOptions>(configuration.GetSection(GeminiOptions.SectionName));
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.Configure<WorkspaceOptions>(configuration.GetSection(WorkspaceOptions.SectionName));
        services.Configure<AttachmentOptions>(configuration.GetSection(AttachmentOptions.SectionName));
        services.Configure<AgentOptions>(configuration.GetSection(AgentOptions.SectionName));

        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IConversationRepository, ConversationRepository>();
        services.AddScoped<IMessageRepository, MessageRepository>();
        services.AddScoped<IAIUsageRepository, AIUsageRepository>();
        services.AddScoped<IWorkspaceRepository, WorkspaceRepository>();
        services.AddScoped<IAttachmentRepository, AttachmentRepository>();
        services.AddScoped<IAgentRunRepository, AgentRunRepository>();
        services.AddScoped<IAgentStepRepository, AgentStepRepository>();
        services.AddScoped<IToolApprovalRepository, ToolApprovalRepository>();
        services.AddScoped<IToolExecutionLogRepository, ToolExecutionLogRepository>();
        services.AddScoped<IToolPolicyRepository, ToolPolicyRepository>();
        services.AddScoped<IFileChangeSetRepository, FileChangeSetRepository>();

        // Project memory (Phase 6)
        services.Configure<KnowledgeOptions>(configuration.GetSection(KnowledgeOptions.SectionName));
        services.AddScoped<IKnowledgeRepository, KnowledgeRepository>();
        services.AddSingleton<ICodeChunker, RoslynCodeChunker>();
        services.AddHostedService<KnowledgeWorker>();

        services.AddSingleton<IFileSystem, LocalFileSystem>();
        services.AddSingleton<IAttachmentStorage, LocalAttachmentStorage>();
        services.AddSingleton<ISnapshotStore, LocalSnapshotStore>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddHostedService<AgentRunWorker>();

        // MCP tool server (Phase 5)
        services.Configure<McpOptions>(configuration.GetSection(McpOptions.SectionName));
        services.AddSingleton<McpToolHost>();
        services.AddSingleton<IMcpToolHost>(sp => sp.GetRequiredService<McpToolHost>());
        services.AddHostedService<McpWarmupService>();

        services.AddSingleton<IPasswordService, PasswordService>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton(sp => JwtSigningKey.Load(
            sp.GetRequiredService<IOptions<JwtOptions>>().Value,
            sp.GetRequiredService<IOptions<StorageOptions>>().Value.ResolveDataRoot()));

        AddAIProvider(services, configuration);
        return services;
    }

    /// <summary>
    /// The local file system and process runner, without database or AI. Used by the MCP server, which runs
    /// tools for one workspace.
    /// </summary>
    public static IServiceCollection AddLocalToolRuntime(this IServiceCollection services)
    {
        services.AddSingleton<IFileSystem, LocalFileSystem>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        return services;
    }

    /// <summary>JWT bearer authentication using the same key and settings as <see cref="JwtTokenService"/>.</summary>
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<JwtSigningKey, IOptions<JwtOptions>>((o, key, jwt) =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Value.Issuer,
                    ValidAudience = jwt.Value.Audience,
                    IssuerSigningKey = key.Key,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "unique_name",
                };
            });
        return services;
    }

    private static void AddAIProvider(IServiceCollection services, IConfiguration configuration)
    {
        var ai = configuration.GetSection(AIOptions.SectionName).Get<AIOptions>() ?? new AIOptions();
        if (string.Equals(ai.Provider, "Fake", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IAIChatService, FakeAIChatService>();
            services.AddSingleton<IEmbeddingService, FakeEmbeddingService>();
            return;
        }

        if (!string.Equals(ai.Provider, "Gemini", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Unknown AI provider '{ai.Provider}'. Use 'Gemini' or 'Fake'.");
        }

        var gemini = configuration.GetSection(GeminiOptions.SectionName).Get<GeminiOptions>() ?? new GeminiOptions();
        var attemptTimeout = TimeSpan.FromSeconds(Math.Max(10, ai.RequestTimeoutSeconds));

        services.AddHttpClient<IAIChatService, GeminiChatService>(client =>
            {
                client.BaseAddress = gemini.BaseUrl;

                // Streams can run for minutes; the resilience handler limits the wait for response headers.
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler(o =>
            {
                o.AttemptTimeout.Timeout = attemptTimeout;
                o.TotalRequestTimeout.Timeout = attemptTimeout * 4;
                o.CircuitBreaker.SamplingDuration = attemptTimeout * 2;
                o.Retry.MaxRetryAttempts = 3;
                o.Retry.UseJitter = true;
            });

        services.AddHttpClient<IEmbeddingService, GeminiEmbeddingService>(client =>
            {
                client.BaseAddress = gemini.BaseUrl;
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler(o =>
            {
                o.AttemptTimeout.Timeout = attemptTimeout;
                o.TotalRequestTimeout.Timeout = attemptTimeout * 4;
                o.CircuitBreaker.SamplingDuration = attemptTimeout * 2;
                o.Retry.MaxRetryAttempts = 4;
                o.Retry.UseJitter = true;
            });
    }
}

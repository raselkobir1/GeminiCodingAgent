using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.Application.Features.Agent.Files;
using GeminiCodingAgent.Application.Features.Agent.Runtime;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Attachments;
using GeminiCodingAgent.Application.Features.Auth;
using GeminiCodingAgent.Application.Features.Chat;
using GeminiCodingAgent.Application.Features.Conversations;
using GeminiCodingAgent.Application.Features.Knowledge;
using GeminiCodingAgent.Application.Features.Usage;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Security;
using Microsoft.Extensions.DependencyInjection;

namespace GeminiCodingAgent.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<AuthManager>();
        services.AddScoped<ConversationManager>();
        services.AddScoped<ChatManager>();
        services.AddScoped<WorkspaceManager>();
        services.AddScoped<WorkspaceFileManager>();
        services.AddScoped<AttachmentManager>();
        services.AddSingleton<SecretFileFilter>();
        services.AddSingleton<PathGuard>();

        // Agent (Phase 3)
        services.AddSingleton<AgentEventHub>();
        services.AddSingleton<AgentRunQueue>();
        services.AddSingleton<AgentRunRegistry>();
        services.AddSingleton<SystemPromptProvider>();
        services.AddScoped<IToolProvider, WorkspaceToolProvider>();
        services.AddScoped<IToolProvider, GitToolProvider>();
        services.AddScoped<IToolProvider, CommandToolProvider>();
        services.AddScoped<IToolProvider, PlanToolProvider>();
        services.AddScoped<IRunDiffSource>(sp => sp.GetRequiredService<ChangeSetManager>());
        services.AddScoped(sp => new ToolRegistry(
            sp.GetServices<IToolProvider>(), sp.GetService<Features.Agent.Tools.Mcp.IMcpToolHost>(), sp.GetRequiredService<WorkspaceManager>()));
        services.AddScoped<FileEditService>();
        services.AddScoped<ToolPolicyManager>();
        services.AddScoped<AgentStepRecorder>();
        services.AddScoped<AgentRunProcessor>();
        services.AddScoped<AgentManager>();
        services.AddScoped<ApprovalManager>();
        services.AddScoped<ChangeSetManager>();
        services.AddScoped<AgentMaintenance>();

        // Project memory (Phase 6)
        services.AddSingleton<KnowledgeQueue>();
        services.AddSingleton<IndexJobTracker>();
        services.AddScoped<ProjectIndexer>();
        services.AddScoped<KnowledgeManager>();
        services.AddScoped<ConversationMemory>();
        services.AddScoped<IToolProvider, KnowledgeToolProvider>();

        // Advanced agent experience (Phase 7)
        services.AddScoped<UsageManager>();
        return services;
    }
}

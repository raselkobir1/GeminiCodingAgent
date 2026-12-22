using GeminiCodingAgent.Application.Features.Attachments;
using GeminiCodingAgent.Application.Features.Auth;
using GeminiCodingAgent.Application.Features.Chat;
using GeminiCodingAgent.Application.Features.Conversations;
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
        return services;
    }
}

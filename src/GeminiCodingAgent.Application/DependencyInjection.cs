using GeminiCodingAgent.Application.Features.Auth;
using GeminiCodingAgent.Application.Features.Chat;
using GeminiCodingAgent.Application.Features.Conversations;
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
        return services;
    }
}

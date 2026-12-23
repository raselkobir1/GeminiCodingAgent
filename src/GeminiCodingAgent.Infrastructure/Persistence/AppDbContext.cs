using GeminiCodingAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace GeminiCodingAgent.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Conversation> Conversations => Set<Conversation>();

    public DbSet<Message> Messages => Set<Message>();

    public DbSet<AIUsageRecord> AIUsageRecords => Set<AIUsageRecord>();

    public DbSet<Workspace> Workspaces => Set<Workspace>();

    public DbSet<MessageAttachment> MessageAttachments => Set<MessageAttachment>();

    public DbSet<AgentRun> AgentRuns => Set<AgentRun>();

    public DbSet<AgentStep> AgentSteps => Set<AgentStep>();

    public DbSet<ToolApproval> ToolApprovals => Set<ToolApproval>();

    public DbSet<ToolExecutionLog> ToolExecutionLogs => Set<ToolExecutionLog>();

    public DbSet<ToolPermissionPolicy> ToolPermissionPolicies => Set<ToolPermissionPolicy>();

    public DbSet<FileChangeSet> FileChangeSets => Set<FileChangeSet>();

    public DbSet<FileChange> FileChanges => Set<FileChange>();

    public DbSet<ProjectFile> ProjectFiles => Set<ProjectFile>();

    public DbSet<ProjectCodeChunk> ProjectCodeChunks => Set<ProjectCodeChunk>();

    public DbSet<ConversationSummary> ConversationSummaries => Set<ConversationSummary>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
}

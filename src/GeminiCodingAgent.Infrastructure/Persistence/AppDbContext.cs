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

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
}

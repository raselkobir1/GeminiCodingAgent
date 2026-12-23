using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GeminiCodingAgent.Infrastructure.Persistence.Configurations;

internal static class EnumColumns
{
    /// <summary>Stores an enum as text with a check constraint listing the allowed values.</summary>
    public static void AsCheckedString<TEntity, TEnum>(this EntityTypeBuilder<TEntity> builder, string table, string column)
        where TEntity : class
        where TEnum : struct, Enum
    {
        var values = string.Join(", ", Enum.GetNames<TEnum>().Select(n => $"'{n}'"));
        builder.ToTable(table, t => t.HasCheckConstraint($"CK_{table}_{column}", $"\"{column}\" IN ({values})"));
    }
}

internal sealed class AgentRunConfiguration : IEntityTypeConfiguration<AgentRun>
{
    public void Configure(EntityTypeBuilder<AgentRun> builder)
    {
        builder.ToTable("AgentRuns");
        builder.AsCheckedString<AgentRun, AgentRunStatus>("AgentRuns", nameof(AgentRun.Status));
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Task).HasMaxLength(AgentRun.MaxTaskLength).IsRequired();
        builder.Property(r => r.Model).HasMaxLength(100).IsRequired();
        builder.Property(r => r.Profile).HasMaxLength(AgentRun.MaxProfileLength).IsRequired().HasDefaultValue("general");
        builder.Property(r => r.Plan).HasMaxLength(AgentRun.MaxPlanLength);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(30);
        builder.Property(r => r.CostUsd).HasPrecision(18, 6);
        builder.Property(r => r.Error).HasMaxLength(2000);
        builder.Property(r => r.Version).IsRowVersion();
        builder.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(r => r.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => new { r.UserId, r.CreatedAt });

        // One active run per workspace, enforced by the database as well.
        builder.HasIndex(r => r.WorkspaceId)
            .IsUnique()
            .HasDatabaseName("IX_AgentRuns_WorkspaceId_Active")
            .HasFilter("\"Status\" IN ('Queued', 'Running', 'AwaitingApproval')");
    }
}

internal sealed class AgentStepConfiguration : IEntityTypeConfiguration<AgentStep>
{
    public void Configure(EntityTypeBuilder<AgentStep> builder)
    {
        builder.ToTable("AgentSteps");
        builder.AsCheckedString<AgentStep, AgentStepKind>("AgentSteps", nameof(AgentStep.Kind));
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Kind).HasConversion<string>().HasMaxLength(30);
        builder.Property(s => s.Outcome).HasConversion<string>().HasMaxLength(30);
        builder.Property(s => s.ToolCallId).HasMaxLength(100);
        builder.Property(s => s.ToolName).HasMaxLength(100);
        builder.Property(s => s.Data).HasColumnType("jsonb");
        builder.Property(s => s.ProviderPayload).HasColumnType("jsonb");
        builder.HasOne<AgentRun>().WithMany().HasForeignKey(s => s.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => new { s.RunId, s.Sequence }).IsUnique();
    }
}

internal sealed class ToolApprovalConfiguration : IEntityTypeConfiguration<ToolApproval>
{
    public void Configure(EntityTypeBuilder<ToolApproval> builder)
    {
        builder.ToTable("ToolApprovals");
        builder.AsCheckedString<ToolApproval, ApprovalStatus>("ToolApprovals", nameof(ToolApproval.Status));
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.ToolCallId).HasMaxLength(100).IsRequired();
        builder.Property(a => a.ToolName).HasMaxLength(100).IsRequired();
        builder.Property(a => a.Arguments).HasColumnType("jsonb").IsRequired();
        builder.Property(a => a.Summary).HasMaxLength(500).IsRequired();
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(30);
        builder.Property(a => a.Reason).HasMaxLength(1000);
        builder.Property(a => a.Version).IsRowVersion();
        builder.HasOne<AgentRun>().WithMany().HasForeignKey(a => a.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(a => new { a.RunId, a.ToolCallId }).IsUnique();
        builder.HasIndex(a => new { a.UserId, a.Status });
    }
}

internal sealed class ToolExecutionLogConfiguration : IEntityTypeConfiguration<ToolExecutionLog>
{
    public void Configure(EntityTypeBuilder<ToolExecutionLog> builder)
    {
        builder.ToTable("ToolExecutionLogs");
        builder.AsCheckedString<ToolExecutionLog, ToolOutcome>("ToolExecutionLogs", nameof(ToolExecutionLog.Outcome));
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.ToolName).HasMaxLength(100).IsRequired();
        builder.Property(l => l.Arguments).IsRequired();
        builder.Property(l => l.Outcome).HasConversion<string>().HasMaxLength(30);
        builder.HasOne<AgentRun>().WithMany().HasForeignKey(l => l.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(l => new { l.WorkspaceId, l.CreatedAt });
        builder.HasIndex(l => l.RunId);
    }
}

internal sealed class ToolPermissionPolicyConfiguration : IEntityTypeConfiguration<ToolPermissionPolicy>
{
    public void Configure(EntityTypeBuilder<ToolPermissionPolicy> builder)
    {
        builder.ToTable("ToolPermissionPolicies");
        builder.AsCheckedString<ToolPermissionPolicy, ToolPolicy>("ToolPermissionPolicies", nameof(ToolPermissionPolicy.Policy));
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.ToolName).HasMaxLength(100).IsRequired();
        builder.Property(p => p.Policy).HasConversion<string>().HasMaxLength(30);
        builder.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(p => p.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => new { p.UserId, p.WorkspaceId, p.ToolName }).IsUnique().AreNullsDistinct(false);
    }
}

internal sealed class FileChangeSetConfiguration : IEntityTypeConfiguration<FileChangeSet>
{
    public void Configure(EntityTypeBuilder<FileChangeSet> builder)
    {
        builder.ToTable("FileChangeSets");
        builder.AsCheckedString<FileChangeSet, ChangeSetStatus>("FileChangeSets", nameof(FileChangeSet.Status));
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(30);
        builder.HasOne<AgentRun>().WithMany().HasForeignKey(s => s.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => s.RunId).IsUnique();
        builder.HasIndex(s => s.UserId);
        builder.HasMany(s => s.Changes).WithOne().HasForeignKey(c => c.ChangeSetId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class FileChangeConfiguration : IEntityTypeConfiguration<FileChange>
{
    public void Configure(EntityTypeBuilder<FileChange> builder)
    {
        builder.ToTable("FileChanges");
        builder.AsCheckedString<FileChange, FileChangeOperation>("FileChanges", nameof(FileChange.Operation));
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Path).HasMaxLength(1000).IsRequired();
        builder.Property(c => c.Operation).HasConversion<string>().HasMaxLength(30);
        builder.Property(c => c.BeforeSha256).HasMaxLength(64);
        builder.Property(c => c.AfterSha256).HasMaxLength(64);
        builder.Property(c => c.SnapshotPath).HasMaxLength(300);
        builder.HasIndex(c => new { c.ChangeSetId, c.Path }).IsUnique();
    }
}

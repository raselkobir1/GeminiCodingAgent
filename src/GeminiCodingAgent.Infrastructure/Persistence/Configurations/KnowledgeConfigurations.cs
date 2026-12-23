using GeminiCodingAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GeminiCodingAgent.Infrastructure.Persistence.Configurations;

// The "Embedding" vector(768) columns and their HNSW indexes are created by the KnowledgeIndex migration with
// SQL and are not part of the EF model: KnowledgeRepository writes and searches them with SQL.

internal sealed class ProjectFileConfiguration : IEntityTypeConfiguration<ProjectFile>
{
    public void Configure(EntityTypeBuilder<ProjectFile> builder)
    {
        builder.ToTable("ProjectFiles");
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).ValueGeneratedNever();
        builder.Property(f => f.Path).HasMaxLength(ProjectFile.MaxPathLength).IsRequired();
        builder.Property(f => f.Sha256).HasMaxLength(64).IsRequired();
        builder.Property(f => f.EmbeddingModel).HasMaxLength(100).IsRequired();
        builder.HasOne<Workspace>().WithMany().HasForeignKey(f => f.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(f => new { f.WorkspaceId, f.Path }).IsUnique();
    }
}

internal sealed class ProjectCodeChunkConfiguration : IEntityTypeConfiguration<ProjectCodeChunk>
{
    public void Configure(EntityTypeBuilder<ProjectCodeChunk> builder)
    {
        builder.ToTable("ProjectCodeChunks");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Path).HasMaxLength(ProjectFile.MaxPathLength).IsRequired();
        builder.Property(c => c.Symbol).HasMaxLength(300);
        builder.Property(c => c.Content).IsRequired();
        builder.Property(c => c.EmbeddingModel).HasMaxLength(100).IsRequired();
        builder.HasOne<Workspace>().WithMany().HasForeignKey(c => c.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ProjectFile>().WithMany().HasForeignKey(c => c.ProjectFileId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => new { c.WorkspaceId, c.EmbeddingModel });
        builder.HasIndex(c => c.ProjectFileId);
    }
}

internal sealed class ConversationSummaryConfiguration : IEntityTypeConfiguration<ConversationSummary>
{
    public void Configure(EntityTypeBuilder<ConversationSummary> builder)
    {
        builder.ToTable("ConversationSummaries");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Summary).HasMaxLength(ConversationSummary.MaxSummaryLength).IsRequired();
        builder.Property(s => s.EmbeddingModel).HasMaxLength(100).IsRequired();
        builder.HasOne<Conversation>().WithMany().HasForeignKey(s => s.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => s.ConversationId).IsUnique();
        builder.HasIndex(s => new { s.UserId, s.EmbeddingModel });
    }
}

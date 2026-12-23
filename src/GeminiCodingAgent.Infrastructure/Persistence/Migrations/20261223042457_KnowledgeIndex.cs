using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GeminiCodingAgent.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class KnowledgeIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // pgvector (the Docker image pgvector/pgvector:pg17 includes it).
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS vector;");

            migrationBuilder.CreateTable(
                name: "ConversationSummaries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Summary = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    MessageCount = table.Column<int>(type: "integer", nullable: false),
                    EmbeddingModel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Dimensions = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConversationSummaries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConversationSummaries_Conversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "Conversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ConversationSummaries_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProjectFiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    ChunkCount = table.Column<int>(type: "integer", nullable: false),
                    EmbeddingModel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Dimensions = table.Column<int>(type: "integer", nullable: false),
                    IndexedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectFiles_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProjectCodeChunks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectFileId = table.Column<Guid>(type: "uuid", nullable: false),
                    Path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ChunkIndex = table.Column<int>(type: "integer", nullable: false),
                    StartLine = table.Column<int>(type: "integer", nullable: false),
                    EndLine = table.Column<int>(type: "integer", nullable: false),
                    Symbol = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Content = table.Column<string>(type: "text", nullable: false),
                    EmbeddingModel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Dimensions = table.Column<int>(type: "integer", nullable: false),
                    IndexedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectCodeChunks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectCodeChunks_ProjectFiles_ProjectFileId",
                        column: x => x.ProjectFileId,
                        principalTable: "ProjectFiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProjectCodeChunks_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConversationSummaries_ConversationId",
                table: "ConversationSummaries",
                column: "ConversationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConversationSummaries_UserId_EmbeddingModel",
                table: "ConversationSummaries",
                columns: new[] { "UserId", "EmbeddingModel" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectCodeChunks_ProjectFileId",
                table: "ProjectCodeChunks",
                column: "ProjectFileId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectCodeChunks_WorkspaceId_EmbeddingModel",
                table: "ProjectCodeChunks",
                columns: new[] { "WorkspaceId", "EmbeddingModel" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectFiles_WorkspaceId_Path",
                table: "ProjectFiles",
                columns: new[] { "WorkspaceId", "Path" },
                unique: true);

            // Vector columns are not in the EF model; KnowledgeRepository reads and writes them with SQL (spec §6.6).
            migrationBuilder.Sql("""ALTER TABLE "ProjectCodeChunks" ADD COLUMN "Embedding" vector(768) NOT NULL;""");
            migrationBuilder.Sql("""ALTER TABLE "ConversationSummaries" ADD COLUMN "Embedding" vector(768) NOT NULL;""");
            migrationBuilder.Sql("""CREATE INDEX "IX_ProjectCodeChunks_Embedding" ON "ProjectCodeChunks" USING hnsw ("Embedding" vector_cosine_ops);""");
            migrationBuilder.Sql("""CREATE INDEX "IX_ConversationSummaries_Embedding" ON "ConversationSummaries" USING hnsw ("Embedding" vector_cosine_ops);""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConversationSummaries");

            migrationBuilder.DropTable(
                name: "ProjectCodeChunks");

            migrationBuilder.DropTable(
                name: "ProjectFiles");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LMSWebUI.AI.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class InitialAiSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "dbo");

            migrationBuilder.CreateTable(
                name: "AiDocuments",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    OriginalFileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    StoredFileName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Extension = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    ExtractedCharacterCount = table.Column<int>(type: "int", nullable: false),
                    ChunkCount = table.Column<int>(type: "int", nullable: false),
                    TenantName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    UploadedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiDocuments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AiDocumentChunks",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AiDocumentId = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EmbeddingStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    EmbeddingJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    EmbeddingDimensions = table.Column<int>(type: "int", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiDocumentChunks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiDocumentChunks_AiDocuments_AiDocumentId",
                        column: x => x.AiDocumentId,
                        principalSchema: "dbo",
                        principalTable: "AiDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiDocumentChunks_AiDocumentId_Sequence",
                schema: "dbo",
                table: "AiDocumentChunks",
                columns: new[] { "AiDocumentId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiDocumentChunks_TenantId_EmbeddingStatus",
                schema: "dbo",
                table: "AiDocumentChunks",
                columns: new[] { "TenantId", "EmbeddingStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_AiDocuments_TenantId_CreatedUtc",
                schema: "dbo",
                table: "AiDocuments",
                columns: new[] { "TenantId", "CreatedUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiDocumentChunks",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AiDocuments",
                schema: "dbo");
        }
    }
}

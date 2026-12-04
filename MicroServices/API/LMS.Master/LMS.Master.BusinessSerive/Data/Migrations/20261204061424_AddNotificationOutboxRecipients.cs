using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LMS.Master.BusinessSerive.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationOutboxRecipients : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NotificationOutboxRecipient",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NotificationOutboxId = table.Column<long>(type: "bigint", nullable: false),
                    TenantName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    StoreCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RecipientEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    RecipientKey = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    RecipientRole = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    MaxAttempts = table.Column<int>(type: "int", nullable: false),
                    ClaimToken = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LockedUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationOutboxRecipient", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NotificationOutboxRecipient_NotificationOutbox_NotificationOutboxId",
                        column: x => x.NotificationOutboxId,
                        principalTable: "NotificationOutbox",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationOutboxRecipient_NotificationOutboxId_RecipientKey",
                table: "NotificationOutboxRecipient",
                columns: new[] { "NotificationOutboxId", "RecipientKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationOutboxRecipient_NotificationOutboxId_Status",
                table: "NotificationOutboxRecipient",
                columns: new[] { "NotificationOutboxId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationOutboxRecipient_TenantName_StoreCode_Status_LockedUntilUtc",
                table: "NotificationOutboxRecipient",
                columns: new[] { "TenantName", "StoreCode", "Status", "LockedUntilUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NotificationOutboxRecipient");
        }
    }
}

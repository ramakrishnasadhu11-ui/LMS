using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LMS.Master.BusinessSerive.Data.Migrations
{
    /// <inheritdoc />
    public partial class PhaseC1TaxConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[TaxInvoiceSettings]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[TaxInvoiceSettings]
    (
        [Id] int NOT NULL IDENTITY(1,1),
        [TenantName] nvarchar(256) NOT NULL,
        [StoreCode] nvarchar(64) NOT NULL,
        [EnableTax] bit NOT NULL,
        [GstPercent] decimal(5,2) NOT NULL,
        [PricesIncludeTax] bit NOT NULL,
        [InvoicePrefix] nvarchar(16) NULL,
        [NextInvoiceNumber] int NOT NULL,
        [InvoiceNumberPadding] int NOT NULL,
        [ResetInvoiceNumberYearly] bit NOT NULL,
        [Notes] nvarchar(300) NULL,
        [CreatedDate] datetime2 NOT NULL,
        [ModifiedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_TaxInvoiceSettings] PRIMARY KEY CLUSTERED ([Id])
    );

    CREATE UNIQUE INDEX [IX_TaxInvoiceSettings_TenantName_StoreCode]
        ON [dbo].[TaxInvoiceSettings] ([TenantName], [StoreCode]);
END
ELSE
BEGIN
    IF EXISTS
    (
        SELECT 1
        FROM sys.columns c
        WHERE c.object_id = OBJECT_ID(N'[dbo].[TaxInvoiceSettings]')
          AND c.name IN (N'TaxMode', N'CountryCode', N'CurrencyCode', N'IsPricesInclusive', N'RowVersion')
    )
        THROW 52100, 'TaxInvoiceSettings has Phase C1 columns but Phase C1 is not recorded; partial migration detected.', 1;

    IF EXISTS
    (
        SELECT 1
        FROM (VALUES
            (N'Id', N'int', 0, 1, 0, 0, 0),
            (N'TenantName', N'nvarchar', 0, 0, 256, 0, 0),
            (N'StoreCode', N'nvarchar', 0, 0, 64, 0, 0),
            (N'EnableTax', N'bit', 0, 0, 0, 0, 0),
            (N'GstPercent', N'decimal', 0, 0, 0, 5, 2),
            (N'PricesIncludeTax', N'bit', 0, 0, 0, 0, 0),
            (N'InvoicePrefix', N'nvarchar', 1, 0, 16, 0, 0),
            (N'NextInvoiceNumber', N'int', 0, 0, 0, 0, 0),
            (N'InvoiceNumberPadding', N'int', 0, 0, 0, 0, 0),
            (N'ResetInvoiceNumberYearly', N'bit', 0, 0, 0, 0, 0),
            (N'Notes', N'nvarchar', 1, 0, 300, 0, 0),
            (N'CreatedDate', N'datetime2', 0, 0, 0, 0, 0),
            (N'ModifiedDate', N'datetime2', 0, 0, 0, 0, 0)
        ) expected(Name, TypeName, IsNullable, IsIdentity, CharacterLength, PrecisionValue, ScaleValue)
        LEFT JOIN sys.columns c
            ON c.object_id = OBJECT_ID(N'[dbo].[TaxInvoiceSettings]')
           AND c.name = expected.Name
        LEFT JOIN sys.types t
            ON t.user_type_id = c.user_type_id
        WHERE c.column_id IS NULL
           OR t.name <> expected.TypeName
           OR c.is_nullable <> expected.IsNullable
           OR c.is_identity <> expected.IsIdentity
           OR (expected.CharacterLength > 0 AND c.max_length <> expected.CharacterLength * 2)
           OR (expected.PrecisionValue > 0 AND (c.precision <> expected.PrecisionValue OR c.scale <> expected.ScaleValue))
    )
        THROW 52101, 'TaxInvoiceSettings has an incompatible or incomplete base column definition.', 1;

    IF NOT EXISTS
    (
        SELECT 1
        FROM sys.indexes i
        INNER JOIN sys.index_columns ic
            ON ic.object_id = i.object_id
           AND ic.index_id = i.index_id
        INNER JOIN sys.columns c
            ON c.object_id = ic.object_id
           AND c.column_id = ic.column_id
        WHERE i.object_id = OBJECT_ID(N'[dbo].[TaxInvoiceSettings]')
          AND i.name = N'PK_TaxInvoiceSettings'
          AND i.is_primary_key = 1
          AND i.type = 1
          AND ic.key_ordinal = 1
          AND c.name = N'Id'
          AND (SELECT COUNT(*) FROM sys.index_columns ic2 WHERE ic2.object_id = i.object_id AND ic2.index_id = i.index_id AND ic2.key_ordinal > 0) = 1
    )
        THROW 52102, 'TaxInvoiceSettings is missing the expected clustered primary key on Id.', 1;

    IF NOT EXISTS
    (
        SELECT 1
        FROM sys.indexes i
        WHERE i.object_id = OBJECT_ID(N'[dbo].[TaxInvoiceSettings]')
          AND i.name = N'IX_TaxInvoiceSettings_TenantName_StoreCode'
          AND i.is_unique = 1
          AND (SELECT COUNT(*) FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0) = 2
          AND EXISTS
          (
              SELECT 1 FROM sys.index_columns ic
              INNER JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
              WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal = 1 AND c.name = N'TenantName'
          )
          AND EXISTS
          (
              SELECT 1 FROM sys.index_columns ic
              INNER JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
              WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal = 2 AND c.name = N'StoreCode'
          )
    )
        THROW 52103, 'TaxInvoiceSettings is missing the expected unique tenant/store index.', 1;
END;
            ");

            migrationBuilder.AddColumn<string>(
                name: "CountryCode",
                table: "TaxInvoiceSettings",
                type: "nvarchar(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CurrencyCode",
                table: "TaxInvoiceSettings",
                type: "nvarchar(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPricesInclusive",
                table: "TaxInvoiceSettings",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "TaxInvoiceSettings",
                type: "rowversion",
                rowVersion: true,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxMode",
                table: "TaxInvoiceSettings",
                type: "nvarchar(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TaxInvoiceComponents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TaxInvoiceSettingsId = table.Column<int>(type: "int", nullable: false),
                    TenantName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    StoreCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RatePercent = table.Column<decimal>(type: "decimal(5,2)", nullable: false),
                    Jurisdiction = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    IsCompound = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    EffectiveFromUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EffectiveToUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    JurisdictionNormalizedKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, computedColumnSql: "COALESCE(NULLIF(LTRIM(RTRIM([Jurisdiction])),N''),N'__NULL__')", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxInvoiceComponents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TaxInvoiceComponents_TaxInvoiceSettings_TaxInvoiceSettingsId",
                        column: x => x.TaxInvoiceSettingsId,
                        principalTable: "TaxInvoiceSettings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TaxInvoiceComponents_TaxInvoiceSettingsId_Code_IsActive",
                table: "TaxInvoiceComponents",
                columns: new[] { "TaxInvoiceSettingsId", "Code", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxInvoiceComponents_TenantName_StoreCode_Code_Priority_JurisdictionNormalizedKey",
                table: "TaxInvoiceComponents",
                columns: new[] { "TenantName", "StoreCode", "Code", "Priority", "JurisdictionNormalizedKey" },
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_TaxInvoiceComponents_TenantName_StoreCode_IsActive",
                table: "TaxInvoiceComponents",
                columns: new[] { "TenantName", "StoreCode", "IsActive" });

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TaxInvoiceComponents");

            migrationBuilder.DropColumn(
                name: "CountryCode",
                table: "TaxInvoiceSettings");

            migrationBuilder.DropColumn(
                name: "CurrencyCode",
                table: "TaxInvoiceSettings");

            migrationBuilder.DropColumn(
                name: "IsPricesInclusive",
                table: "TaxInvoiceSettings");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "TaxInvoiceSettings");

            migrationBuilder.DropColumn(
                name: "TaxMode",
                table: "TaxInvoiceSettings");
        }
    }
}

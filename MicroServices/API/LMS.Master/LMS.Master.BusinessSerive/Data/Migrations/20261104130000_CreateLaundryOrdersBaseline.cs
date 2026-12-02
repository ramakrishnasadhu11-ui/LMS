using System;
using LMS.Master.BusinessSerive.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LMS.Master.BusinessSerive.Data.Migrations
{
    [DbContext(typeof(MasterDbContext))]
    [Migration("20261104130000_CreateLaundryOrdersBaseline")]
    public partial class CreateLaundryOrdersBaseline : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[LaundryOrders]', N'U') IS NOT NULL
BEGIN
    DECLARE @LaundryOrdersObjectId int = OBJECT_ID(N'[dbo].[LaundryOrders]', N'U');

    DECLARE @ExpectedColumns table
    (
        ColumnId int NOT NULL,
        ColumnName sysname NOT NULL,
        TypeName sysname NOT NULL,
        MaxLength smallint NOT NULL,
        PrecisionValue tinyint NOT NULL,
        ScaleValue tinyint NOT NULL,
        IsNullable bit NOT NULL,
        IsIdentity bit NOT NULL
    );

    INSERT INTO @ExpectedColumns
        (ColumnId, ColumnName, TypeName, MaxLength, PrecisionValue, ScaleValue, IsNullable, IsIdentity)
    VALUES
        (1,  N'Id',            N'int',       4,    10, 0, 0, 1),
        (2,  N'TenantName',    N'nvarchar',  512,   0, 0, 0, 0),
        (3,  N'StoreCode',     N'nvarchar',  128,   0, 0, 0, 0),
        (4,  N'CustCode',      N'nvarchar',  128,   0, 0, 0, 0),
        (5,  N'CustomerName',  N'nvarchar',  512,   0, 0, 0, 0),
        (6,  N'OrderNo',       N'nvarchar',  128,   0, 0, 0, 0),
        (7,  N'ServiceType',   N'nvarchar',  128,   0, 0, 0, 0),
        (8,  N'OrderMode',     N'nvarchar',   32,   0, 0, 0, 0),
        (9,  N'WeightInKg',    N'decimal',    9,  18, 3, 0, 0),
        (10, N'RatePerKg',     N'decimal',    9,  18, 2, 0, 0),
        (11, N'OrderAmount',   N'decimal',    9,  18, 2, 0, 0),
        (12, N'SubTotal',      N'decimal',    9,  18, 2, 0, 0),
        (13, N'TaxPercent',    N'decimal',    5,   5, 2, 0, 0),
        (14, N'TaxAmount',     N'decimal',    9,  18, 2, 0, 0),
        (15, N'CgstAmount',    N'decimal',    9,  18, 2, 0, 0),
        (16, N'SgstAmount',    N'decimal',    9,  18, 2, 0, 0),
        (17, N'TotalAmount',   N'decimal',    9,  18, 2, 0, 0),
        (18, N'InvoiceNo',     N'nvarchar',   64,   0, 0, 1, 0),
        (19, N'Status',        N'nvarchar',  128,   0, 0, 1, 0),
        (20, N'AdvanceUsed',   N'decimal',    9,  18, 2, 0, 0),
        (21, N'NetPayable',    N'decimal',    9,  18, 2, 0, 0),
        (22, N'PaymentMode',   N'nvarchar',  128,   0, 0, 0, 0),
        (23, N'Notes',        N'nvarchar', 1000,   0, 0, 1, 0),
        (24, N'CreatedDate',   N'datetime2',   8,  27, 7, 0, 0),
        (25, N'PaidNow',       N'decimal',    9,  18, 2, 0, 0),
        (26, N'PendingAmount', N'decimal',    9,  18, 2, 0, 0);

    IF (SELECT COUNT(*) FROM sys.columns WHERE object_id = @LaundryOrdersObjectId) <> 26
       OR EXISTS
       (
           SELECT 1
           FROM @ExpectedColumns expected
           LEFT JOIN sys.columns actual
             ON actual.object_id = @LaundryOrdersObjectId
            AND actual.column_id = expected.ColumnId
           LEFT JOIN sys.types actualType
             ON actualType.user_type_id = actual.user_type_id
            LEFT JOIN sys.identity_columns actualIdentity
              ON actualIdentity.object_id = actual.object_id
             AND actualIdentity.column_id = actual.column_id
           WHERE actual.column_id IS NULL
              OR actual.name <> expected.ColumnName
              OR actualType.name <> expected.TypeName
              OR actual.max_length <> expected.MaxLength
              OR actual.precision <> expected.PrecisionValue
              OR actual.scale <> expected.ScaleValue
              OR actual.is_nullable <> expected.IsNullable
              OR actual.is_identity <> expected.IsIdentity
               OR (expected.ColumnName = N'Id'
                   AND (actualIdentity.object_id IS NULL
                        OR CONVERT(decimal(38,10), actualIdentity.seed_value) <> 1
                        OR CONVERT(decimal(38,10), actualIdentity.increment_value) <> 1))
       )
    BEGIN
        THROW 52202, 'LaundryOrders has an incompatible or incomplete schema.', 1;
    END;

    DECLARE @ExpectedIndexes table
    (
        IndexName sysname NOT NULL,
        IsUnique bit NOT NULL,
        IndexType tinyint NOT NULL,
        IsPrimaryKey bit NOT NULL,
        KeyOrdinal int NOT NULL,
        ColumnName sysname NOT NULL
    );

    INSERT INTO @ExpectedIndexes
        (IndexName, IsUnique, IndexType, IsPrimaryKey, KeyOrdinal, ColumnName)
    VALUES
        (N'PK_LaundryOrders', 1, 1, 1, 1, N'Id'),
        (N'IX_LaundryOrders_OrderNo', 1, 2, 0, 1, N'OrderNo'),
        (N'IX_LaundryOrders_TenantName_StoreCode_CustCode', 0, 2, 0, 1, N'TenantName'),
        (N'IX_LaundryOrders_TenantName_StoreCode_CustCode', 0, 2, 0, 2, N'StoreCode'),
        (N'IX_LaundryOrders_TenantName_StoreCode_CustCode', 0, 2, 0, 3, N'CustCode');

    IF (SELECT COUNT(*)
        FROM sys.indexes
        WHERE object_id = @LaundryOrdersObjectId
          AND is_hypothetical = 0
          AND type <> 0) <> 3
       OR EXISTS
       (
           SELECT 1
           FROM
           (
               SELECT DISTINCT IndexName, IsUnique, IndexType, IsPrimaryKey
               FROM @ExpectedIndexes
           ) expected
           LEFT JOIN sys.indexes actual
             ON actual.object_id = @LaundryOrdersObjectId
            AND actual.name = expected.IndexName
           WHERE actual.index_id IS NULL
              OR actual.is_unique <> expected.IsUnique
              OR actual.type <> expected.IndexType
              OR actual.is_primary_key <> expected.IsPrimaryKey
              OR actual.is_unique_constraint <> 0
              OR actual.has_filter <> 0
               OR actual.is_disabled <> 0
       )
       OR EXISTS
       (
           SELECT 1
           FROM sys.indexes actual
           WHERE actual.object_id = @LaundryOrdersObjectId
             AND actual.is_hypothetical = 0
              AND actual.type <> 0
             AND NOT EXISTS
             (
                 SELECT 1
                 FROM
                 (
                     SELECT DISTINCT IndexName
                     FROM @ExpectedIndexes
                 ) expected
                 WHERE expected.IndexName = actual.name
             )
       )
       OR EXISTS
       (
           SELECT 1
           FROM @ExpectedIndexes expected
           LEFT JOIN sys.indexes actual
             ON actual.object_id = @LaundryOrdersObjectId
            AND actual.name = expected.IndexName
           LEFT JOIN sys.index_columns actualKey
             ON actualKey.object_id = actual.object_id
            AND actualKey.index_id = actual.index_id
            AND actualKey.key_ordinal = expected.KeyOrdinal
           LEFT JOIN sys.columns actualColumn
             ON actualColumn.object_id = actualKey.object_id
            AND actualColumn.column_id = actualKey.column_id
           WHERE actual.index_id IS NULL
              OR actualKey.key_ordinal IS NULL
              OR actualColumn.name <> expected.ColumnName
              OR actualKey.is_descending_key <> 0
       )
       OR EXISTS
       (
           SELECT 1
           FROM sys.indexes actual
           WHERE actual.object_id = @LaundryOrdersObjectId
             AND actual.is_hypothetical = 0
              AND actual.type <> 0
             AND
             (
                 (SELECT COUNT(*)
                  FROM sys.index_columns actualKey
                  WHERE actualKey.object_id = actual.object_id
                    AND actualKey.index_id = actual.index_id
                    AND actualKey.key_ordinal > 0) <>
                 (SELECT COUNT(*)
                  FROM @ExpectedIndexes expected
                  WHERE expected.IndexName = actual.name)
                 OR EXISTS
                 (
                     SELECT 1
                     FROM sys.index_columns included
                     WHERE included.object_id = actual.object_id
                       AND included.index_id = actual.index_id
                       AND included.key_ordinal = 0
                 )
             )
       )
    BEGIN
        THROW 52203, 'LaundryOrders has incompatible or incomplete indexes.', 1;
    END;
END
ELSE
BEGIN
    IF EXISTS
    (
        SELECT 1
        FROM dbo.__EFMigrationsHistory
        WHERE MigrationId IN
        (
            N'20261105051342_AddLaundryOrderTaxLines',
            N'20261117054518_AddTopUpServiceDomain'
        )
    )
    BEGIN
        THROW 52201, 'LaundryOrders is absent but a dependent migration is already recorded.', 1;
    END;

    CREATE TABLE [dbo].[LaundryOrders]
    (
        [Id] int NOT NULL IDENTITY(1,1),
        [TenantName] nvarchar(256) NOT NULL,
        [StoreCode] nvarchar(64) NOT NULL,
        [CustCode] nvarchar(64) NOT NULL,
        [CustomerName] nvarchar(256) NOT NULL,
        [OrderNo] nvarchar(64) NOT NULL,
        [ServiceType] nvarchar(64) NOT NULL,
        [OrderMode] nvarchar(16) NOT NULL,
        [WeightInKg] decimal(18,3) NOT NULL,
        [RatePerKg] decimal(18,2) NOT NULL,
        [OrderAmount] decimal(18,2) NOT NULL,
        [SubTotal] decimal(18,2) NOT NULL,
        [TaxPercent] decimal(5,2) NOT NULL,
        [TaxAmount] decimal(18,2) NOT NULL,
        [CgstAmount] decimal(18,2) NOT NULL,
        [SgstAmount] decimal(18,2) NOT NULL,
        [TotalAmount] decimal(18,2) NOT NULL,
        [InvoiceNo] nvarchar(32) NULL,
        [Status] nvarchar(64) NULL,
        [AdvanceUsed] decimal(18,2) NOT NULL,
        [NetPayable] decimal(18,2) NOT NULL,
        [PaymentMode] nvarchar(64) NOT NULL,
        [Notes] nvarchar(500) NULL,
        [CreatedDate] datetime2 NOT NULL,
        [PaidNow] decimal(18,2) NOT NULL,
        [PendingAmount] decimal(18,2) NOT NULL,
        CONSTRAINT [PK_LaundryOrders] PRIMARY KEY CLUSTERED ([Id] ASC)
    );

    CREATE UNIQUE NONCLUSTERED INDEX [IX_LaundryOrders_OrderNo]
        ON [dbo].[LaundryOrders] ([OrderNo] ASC);

    CREATE NONCLUSTERED INDEX [IX_LaundryOrders_TenantName_StoreCode_CustCode]
        ON [dbo].[LaundryOrders] ([TenantName] ASC, [StoreCode] ASC, [CustCode] ASC);
END;
", suppressTransaction: false);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}

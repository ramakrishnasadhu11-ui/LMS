IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923104941_InitialSqlServer'
)
BEGIN
    CREATE TABLE [Customers] (
        [Id] int NOT NULL IDENTITY,
        [CustomerName] nvarchar(256) NOT NULL,
        [Address] nvarchar(512) NULL,
        [StoreCode] nvarchar(64) NULL,
        [TenantName] nvarchar(256) NULL,
        [CustCode] nvarchar(64) NULL,
        [CreatedDate] datetime2 NOT NULL,
        [ModifiedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_Customers] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923104941_InitialSqlServer'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Customers_CustCode] ON [Customers] ([CustCode]) WHERE [CustCode] IS NOT NULL');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923104941_InitialSqlServer'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Customers_CustomerName] ON [Customers] ([CustomerName]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923104941_InitialSqlServer'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260923104941_InitialSqlServer', N'8.0.31');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923163000_MakeCustomerAddressRequired'
)
BEGIN
    UPDATE Customers SET Address = '' WHERE Address IS NULL
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923163000_MakeCustomerAddressRequired'
)
BEGIN
    DECLARE @var0 sysname;
    SELECT @var0 = [d].[name]
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Customers]') AND [c].[name] = N'Address');
    IF @var0 IS NOT NULL EXEC(N'ALTER TABLE [Customers] DROP CONSTRAINT [' + @var0 + '];');
    ALTER TABLE [Customers] ALTER COLUMN [Address] nvarchar(512) NOT NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923163000_MakeCustomerAddressRequired'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260923163000_MakeCustomerAddressRequired', N'8.0.31');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923170000_AddCustomerOptionalFields'
)
BEGIN
    ALTER TABLE [Customers] ADD [BarCode] nvarchar(64) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923170000_AddCustomerOptionalFields'
)
BEGIN
    ALTER TABLE [Customers] ADD [Email] nvarchar(256) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923170000_AddCustomerOptionalFields'
)
BEGIN
    ALTER TABLE [Customers] ADD [MembershipId] nvarchar(64) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923170000_AddCustomerOptionalFields'
)
BEGIN
    ALTER TABLE [Customers] ADD [PhoneNumber] nvarchar(32) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260923170000_AddCustomerOptionalFields'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260923170000_AddCustomerOptionalFields', N'8.0.31');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260924100000_AddCustomerPreferencesTable'
)
BEGIN
    CREATE TABLE [CustomerPreferences] (
        [Id] int NOT NULL IDENTITY,
        [TenantName] nvarchar(256) NOT NULL,
        [StoreCode] nvarchar(64) NOT NULL,
        [DefaultServiceType] nvarchar(64) NULL,
        [DefaultPaymentMode] nvarchar(64) NULL,
        [DefaultStarchLevel] nvarchar(32) NULL,
        [CreatedDate] datetime2 NOT NULL,
        [ModifiedDate] datetime2 NOT NULL,
        CONSTRAINT [PK_CustomerPreferences] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260924100000_AddCustomerPreferencesTable'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_CustomerPreferences_TenantName_StoreCode] ON [CustomerPreferences] ([TenantName], [StoreCode]) WHERE [TenantName] IS NOT NULL AND [StoreCode] IS NOT NULL');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260924100000_AddCustomerPreferencesTable'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260924100000_AddCustomerPreferencesTable', N'8.0.31');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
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
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
    ALTER TABLE [TaxInvoiceSettings] ADD [CountryCode] nvarchar(8) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
    ALTER TABLE [TaxInvoiceSettings] ADD [CurrencyCode] nvarchar(8) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
    ALTER TABLE [TaxInvoiceSettings] ADD [IsPricesInclusive] bit NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
    ALTER TABLE [TaxInvoiceSettings] ADD [RowVersion] rowversion NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
    ALTER TABLE [TaxInvoiceSettings] ADD [TaxMode] nvarchar(24) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
    CREATE TABLE [TaxInvoiceComponents] (
        [Id] int NOT NULL IDENTITY,
        [TaxInvoiceSettingsId] int NOT NULL,
        [TenantName] nvarchar(256) NOT NULL,
        [StoreCode] nvarchar(64) NOT NULL,
        [Code] nvarchar(32) NOT NULL,
        [DisplayName] nvarchar(128) NOT NULL,
        [RatePercent] decimal(5,2) NOT NULL,
        [Jurisdiction] nvarchar(64) NULL,
        [Priority] int NOT NULL,
        [IsCompound] bit NOT NULL,
        [IsActive] bit NOT NULL,
        [EffectiveFromUtc] datetime2 NULL,
        [EffectiveToUtc] datetime2 NULL,
        [CreatedDate] datetime2 NOT NULL,
        [ModifiedDate] datetime2 NOT NULL,
        [RowVersion] rowversion NULL,
        [JurisdictionNormalizedKey] AS COALESCE(NULLIF(LTRIM(RTRIM([Jurisdiction])),N''),N'__NULL__') PERSISTED,
        CONSTRAINT [PK_TaxInvoiceComponents] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TaxInvoiceComponents_TaxInvoiceSettings_TaxInvoiceSettingsId] FOREIGN KEY ([TaxInvoiceSettingsId]) REFERENCES [TaxInvoiceSettings] ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
    CREATE INDEX [IX_TaxInvoiceComponents_TaxInvoiceSettingsId_Code_IsActive] ON [TaxInvoiceComponents] ([TaxInvoiceSettingsId], [Code], [IsActive]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_TaxInvoiceComponents_TenantName_StoreCode_Code_Priority_JurisdictionNormalizedKey] ON [TaxInvoiceComponents] ([TenantName], [StoreCode], [Code], [Priority], [JurisdictionNormalizedKey]) WHERE [IsActive] = 1');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
    CREATE INDEX [IX_TaxInvoiceComponents_TenantName_StoreCode_IsActive] ON [TaxInvoiceComponents] ([TenantName], [StoreCode], [IsActive]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104120255_PhaseC1TaxConfiguration'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261104120255_PhaseC1TaxConfiguration', N'8.0.31');
END;
GO

COMMIT;
GO


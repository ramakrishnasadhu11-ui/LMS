IF OBJECT_ID(N'[dbo].[__EFMigrationsHistory_Ai]') IS NULL
BEGIN
    CREATE TABLE [dbo].[__EFMigrationsHistory_Ai] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory_Ai] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory_Ai]
    WHERE [MigrationId] = N'20261218142831_InitialAiSchema'
)
BEGIN
    CREATE TABLE [dbo].[AiDocuments] (
        [Id] nvarchar(32) NOT NULL,
        [TenantId] nvarchar(128) NOT NULL,
        [OriginalFileName] nvarchar(260) NOT NULL,
        [StoredFileName] nvarchar(100) NOT NULL,
        [ContentType] nvarchar(128) NOT NULL,
        [Extension] nvarchar(10) NOT NULL,
        [FileSizeBytes] bigint NOT NULL,
        [ExtractedCharacterCount] int NOT NULL,
        [ChunkCount] int NOT NULL,
        [TenantName] nvarchar(256) NULL,
        [UploadedByUserId] nvarchar(450) NULL,
        [Status] nvarchar(32) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_AiDocuments] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory_Ai]
    WHERE [MigrationId] = N'20261218142831_InitialAiSchema'
)
BEGIN
    CREATE TABLE [dbo].[AiDocumentChunks] (
        [Id] bigint NOT NULL IDENTITY,
        [AiDocumentId] nvarchar(32) NOT NULL,
        [TenantId] nvarchar(128) NOT NULL,
        [Sequence] int NOT NULL,
        [Text] nvarchar(max) NOT NULL,
        [EmbeddingStatus] nvarchar(32) NOT NULL,
        [EmbeddingJson] nvarchar(max) NULL,
        [EmbeddingDimensions] int NULL,
        [CreatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_AiDocumentChunks] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AiDocumentChunks_AiDocuments_AiDocumentId] FOREIGN KEY ([AiDocumentId]) REFERENCES [dbo].[AiDocuments] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory_Ai]
    WHERE [MigrationId] = N'20261218142831_InitialAiSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AiDocumentChunks_AiDocumentId_Sequence] ON [dbo].[AiDocumentChunks] ([AiDocumentId], [Sequence]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory_Ai]
    WHERE [MigrationId] = N'20261218142831_InitialAiSchema'
)
BEGIN
    CREATE INDEX [IX_AiDocumentChunks_TenantId_EmbeddingStatus] ON [dbo].[AiDocumentChunks] ([TenantId], [EmbeddingStatus]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory_Ai]
    WHERE [MigrationId] = N'20261218142831_InitialAiSchema'
)
BEGIN
    CREATE INDEX [IX_AiDocuments_TenantId_CreatedUtc] ON [dbo].[AiDocuments] ([TenantId], [CreatedUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [dbo].[__EFMigrationsHistory_Ai]
    WHERE [MigrationId] = N'20261218142831_InitialAiSchema'
)
BEGIN
    INSERT INTO [dbo].[__EFMigrationsHistory_Ai] ([MigrationId], [ProductVersion])
    VALUES (N'20261218142831_InitialAiSchema', N'8.0.31');
END;
GO

COMMIT;
GO


SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @MigrationId nvarchar(150) = N'20261129062018_AddNotificationOutbox';
DECLARE @ProductVersion nvarchar(32) = N'8.0.31';
DECLARE @TableName sysname = N'NotificationOutbox';
DECLARE @UniqueIndexName sysname = N'IX_NotificationOutbox_TenantName_StoreCode_OrderNo_NotificationType';
DECLARE @ClaimIndexName sysname = N'IX_NotificationOutbox_TenantName_StoreCode_Status_LockedUntilUtc';

BEGIN TRY
	BEGIN TRANSACTION;

	IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
		THROW 51000, 'EF migrations history table dbo.__EFMigrationsHistory does not exist. Stop and investigate the target database.', 1;

	DECLARE @MigrationAlreadyApplied bit =
		CASE WHEN EXISTS
		(
			SELECT 1
			FROM dbo.__EFMigrationsHistory WITH (UPDLOCK, HOLDLOCK)
			WHERE MigrationId = @MigrationId
		) THEN 1 ELSE 0 END;

	IF OBJECT_ID(N'dbo.NotificationOutbox', N'U') IS NULL
	BEGIN
		IF @MigrationAlreadyApplied = 1
			THROW 51001, 'Migration history says AddNotificationOutbox is applied, but dbo.NotificationOutbox is absent.', 1;

		CREATE TABLE dbo.NotificationOutbox
		(
			Id bigint IDENTITY(1,1) NOT NULL,
			TenantName nvarchar(256) NOT NULL,
			StoreCode nvarchar(64) NOT NULL,
			OrderNo nvarchar(64) NOT NULL,
			NotificationType nvarchar(64) NOT NULL,
			IdempotencyKey nvarchar(256) NOT NULL,
			Status nvarchar(16) NOT NULL,
			AttemptCount int NOT NULL,
			MaxAttempts int NOT NULL,
			ClaimToken nvarchar(64) NULL,
			LastError nvarchar(2000) NULL,
			CreatedAtUtc datetime2 NOT NULL,
			UpdatedAtUtc datetime2 NOT NULL,
			SentAtUtc datetime2 NULL,
			LockedUntilUtc datetime2 NULL,
			CONSTRAINT PK_NotificationOutbox PRIMARY KEY (Id)
		);
	END;

	DECLARE @ExpectedColumns TABLE
	(
		ColumnName sysname NOT NULL PRIMARY KEY,
		TypeName sysname NOT NULL,
		MaxLengthBytes smallint NOT NULL,
		PrecisionValue tinyint NOT NULL,
		IsNullable bit NOT NULL,
		IsIdentity bit NOT NULL
	);

	INSERT INTO @ExpectedColumns (ColumnName, TypeName, MaxLengthBytes, PrecisionValue, IsNullable, IsIdentity)
	VALUES
		(N'Id', N'bigint', 8, 0, 0, 1),
		(N'TenantName', N'nvarchar', 512, 0, 0, 0),
		(N'StoreCode', N'nvarchar', 128, 0, 0, 0),
		(N'OrderNo', N'nvarchar', 128, 0, 0, 0),
		(N'NotificationType', N'nvarchar', 128, 0, 0, 0),
		(N'IdempotencyKey', N'nvarchar', 512, 0, 0, 0),
		(N'Status', N'nvarchar', 32, 0, 0, 0),
		(N'AttemptCount', N'int', 4, 0, 0, 0),
		(N'MaxAttempts', N'int', 4, 0, 0, 0),
		(N'ClaimToken', N'nvarchar', 128, 0, 1, 0),
		(N'LastError', N'nvarchar', 4000, 0, 1, 0),
		(N'CreatedAtUtc', N'datetime2', 8, 7, 0, 0),
		(N'UpdatedAtUtc', N'datetime2', 8, 7, 0, 0),
		(N'SentAtUtc', N'datetime2', 8, 7, 1, 0),
		(N'LockedUntilUtc', N'datetime2', 8, 7, 1, 0);

	IF EXISTS
	(
		SELECT ColumnName, TypeName, MaxLengthBytes, PrecisionValue, IsNullable, IsIdentity
		FROM @ExpectedColumns
		EXCEPT
		SELECT c.name, t.name, c.max_length, c.scale, c.is_nullable, c.is_identity
		FROM sys.tables tb
		JOIN sys.columns c ON c.object_id = tb.object_id
		JOIN sys.types t ON t.user_type_id = c.user_type_id
		WHERE tb.schema_id = SCHEMA_ID(N'dbo') AND tb.name = @TableName
	)
	OR EXISTS
	(
		SELECT c.name, t.name, c.max_length, c.scale, c.is_nullable, c.is_identity
		FROM sys.tables tb
		JOIN sys.columns c ON c.object_id = tb.object_id
		JOIN sys.types t ON t.user_type_id = c.user_type_id
		WHERE tb.schema_id = SCHEMA_ID(N'dbo') AND tb.name = @TableName
		EXCEPT
		SELECT ColumnName, TypeName, MaxLengthBytes, PrecisionValue, IsNullable, IsIdentity
		FROM @ExpectedColumns
	)
		THROW 51002, 'dbo.NotificationOutbox exists but its columns, SQL types, lengths, datetime2 precision, nullability, identity, or column set do not exactly match the migration.', 1;

	IF NOT EXISTS
	(
		SELECT 1
		FROM sys.identity_columns ic
		WHERE ic.object_id = OBJECT_ID(N'dbo.NotificationOutbox')
		  AND ic.name = N'Id'
		  AND CONVERT(decimal(38, 0), ic.seed_value) = 1
		  AND CONVERT(decimal(38, 0), ic.increment_value) = 1
	)
		THROW 51005, 'dbo.NotificationOutbox.Id does not have the exact IDENTITY(1,1) seed and increment.', 1;

	IF EXISTS
	(
		SELECT 1
		FROM sys.key_constraints kc
		WHERE kc.parent_object_id = OBJECT_ID(N'dbo.NotificationOutbox')
		  AND kc.type = 'UQ'
	)
		THROW 51006, 'dbo.NotificationOutbox has an unexpected unique constraint.', 1;

	IF EXISTS
	(
		SELECT 1
		FROM sys.indexes i
		WHERE i.object_id = OBJECT_ID(N'dbo.NotificationOutbox')
		  AND i.index_id > 0
		  AND
		  (
			  i.name IS NULL
			  OR i.name NOT IN
			  (
				  N'PK_NotificationOutbox',
				  @UniqueIndexName,
				  @ClaimIndexName
			  )
		  )
	)
		THROW 51007, 'dbo.NotificationOutbox has an unexpected index or unique index.', 1;

	IF NOT EXISTS
	(
		SELECT 1
		FROM sys.key_constraints kc
		JOIN sys.indexes i ON i.object_id = kc.parent_object_id AND i.index_id = kc.unique_index_id
		WHERE kc.parent_object_id = OBJECT_ID(N'dbo.NotificationOutbox')
		  AND kc.name = N'PK_NotificationOutbox'
		  AND i.is_primary_key = 1
		  AND i.is_unique = 1
		  AND i.type = 1
		  AND i.type_desc = N'CLUSTERED'
		  AND i.is_disabled = 0
		  AND i.is_hypothetical = 0
		  AND i.has_filter = 0
		  AND i.filter_definition IS NULL
		  AND (SELECT COUNT(*) FROM sys.index_columns WHERE object_id = i.object_id AND index_id = i.index_id AND key_ordinal > 0) = 1
		  AND NOT EXISTS (SELECT 1 FROM sys.index_columns WHERE object_id = i.object_id AND index_id = i.index_id AND is_included_column = 1)
		  AND EXISTS
		  (
			  SELECT 1
			  FROM sys.index_columns ic
			  JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
			  WHERE ic.object_id = i.object_id
				AND ic.index_id = i.index_id
				AND ic.key_ordinal = 1
				AND ic.is_descending_key = 0
				AND c.name = N'Id'
		  )
	)
		THROW 51003, 'dbo.NotificationOutbox is missing the exact PK_NotificationOutbox primary key on Id.', 1;

	DECLARE @ExpectedIndexColumns TABLE
	(
		IndexName sysname NOT NULL,
		KeyOrdinal int NOT NULL,
		ColumnName sysname NOT NULL,
		IsUnique bit NOT NULL,
		PRIMARY KEY (IndexName, KeyOrdinal)
	);

	INSERT INTO @ExpectedIndexColumns (IndexName, KeyOrdinal, ColumnName, IsUnique)
	VALUES
		(@UniqueIndexName, 1, N'TenantName', 1),
		(@UniqueIndexName, 2, N'StoreCode', 1),
		(@UniqueIndexName, 3, N'OrderNo', 1),
		(@UniqueIndexName, 4, N'NotificationType', 1),
		(@ClaimIndexName, 1, N'TenantName', 0),
		(@ClaimIndexName, 2, N'StoreCode', 0),
		(@ClaimIndexName, 3, N'Status', 0),
		(@ClaimIndexName, 4, N'LockedUntilUtc', 0);

	DECLARE @IndexName sysname;
	DECLARE IndexValidationCursor CURSOR LOCAL FAST_FORWARD FOR
		SELECT DISTINCT IndexName FROM @ExpectedIndexColumns;

	OPEN IndexValidationCursor;
	FETCH NEXT FROM IndexValidationCursor INTO @IndexName;
	WHILE @@FETCH_STATUS = 0
	BEGIN
		IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.NotificationOutbox') AND name = @IndexName)
		   AND NOT EXISTS
		(
			SELECT 1
			FROM sys.indexes i
			WHERE i.object_id = OBJECT_ID(N'dbo.NotificationOutbox')
			  AND i.name = @IndexName
			  AND i.is_unique = (SELECT TOP (1) IsUnique FROM @ExpectedIndexColumns WHERE IndexName = @IndexName)
			  AND i.type = 2
			  AND i.type_desc = N'NONCLUSTERED'
			  AND i.is_primary_key = 0
			  AND i.is_disabled = 0
			  AND i.is_hypothetical = 0
			  AND i.has_filter = 0
			  AND i.filter_definition IS NULL
			  AND (SELECT COUNT(*) FROM sys.index_columns WHERE object_id = i.object_id AND index_id = i.index_id AND key_ordinal > 0) =
				  (SELECT COUNT(*) FROM @ExpectedIndexColumns WHERE IndexName = @IndexName)
			  AND NOT EXISTS
			  (
				  SELECT 1
				  FROM sys.index_columns ic
				  WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 1
			  )
			  AND NOT EXISTS
			  (
				  SELECT 1
				  FROM @ExpectedIndexColumns e
				  LEFT JOIN sys.index_columns ic
					ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal = e.KeyOrdinal
				  LEFT JOIN sys.columns c
					ON c.object_id = ic.object_id AND c.column_id = ic.column_id
				  WHERE e.IndexName = @IndexName
					AND (c.name IS NULL OR c.name <> e.ColumnName OR ic.is_descending_key <> 0)
			  )
		)
			THROW 51004, 'An expected NotificationOutbox index is missing or does not exactly match the migration.', 1;

		FETCH NEXT FROM IndexValidationCursor INTO @IndexName;
	END;
	CLOSE IndexValidationCursor;
	DEALLOCATE IndexValidationCursor;

	IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.NotificationOutbox') AND name = @UniqueIndexName)
		CREATE UNIQUE INDEX IX_NotificationOutbox_TenantName_StoreCode_OrderNo_NotificationType
			ON dbo.NotificationOutbox (TenantName, StoreCode, OrderNo, NotificationType);

	IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.NotificationOutbox') AND name = @ClaimIndexName)
		CREATE INDEX IX_NotificationOutbox_TenantName_StoreCode_Status_LockedUntilUtc
			ON dbo.NotificationOutbox (TenantName, StoreCode, Status, LockedUntilUtc);

	IF
	(
		SELECT COUNT(*)
		FROM sys.indexes
		WHERE object_id = OBJECT_ID(N'dbo.NotificationOutbox')
		  AND index_id > 0
	) <> 3
		THROW 51008, 'dbo.NotificationOutbox does not have exactly the primary key and two migration indexes.', 1;

	IF @MigrationAlreadyApplied = 0
	BEGIN
		INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
		VALUES (@MigrationId, @ProductVersion);
	END;

	COMMIT TRANSACTION;
END TRY
BEGIN CATCH
	IF XACT_STATE() <> 0
		ROLLBACK TRANSACTION;
	THROW;
END CATCH;

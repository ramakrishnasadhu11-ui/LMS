SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @MigrationId nvarchar(150) = N'20261204061424_AddNotificationOutboxRecipients';
DECLARE @ProductVersion nvarchar(32) = N'8.0.31';

BEGIN TRY
	BEGIN TRANSACTION;

	IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
	BEGIN
		THROW 51000, 'EF migrations history table dbo.__EFMigrationsHistory does not exist. Stop and investigate the target database.', 1;
	END;

	DECLARE @MigrationAlreadyApplied bit =
		CASE WHEN EXISTS
		(
			SELECT 1
			FROM dbo.__EFMigrationsHistory WITH (UPDLOCK, HOLDLOCK)
			WHERE MigrationId = @MigrationId
		) THEN 1 ELSE 0 END;

	IF @MigrationAlreadyApplied = 0
	BEGIN
		IF OBJECT_ID(N'dbo.NotificationOutboxRecipient', N'U') IS NOT NULL
		BEGIN
			THROW 51001, 'dbo.NotificationOutboxRecipient already exists but the migration is not recorded as applied. Stop and investigate the target database.', 1;
		END;

		CREATE TABLE dbo.NotificationOutboxRecipient
		(
			Id bigint IDENTITY(1,1) NOT NULL,
			NotificationOutboxId bigint NOT NULL,
			TenantName nvarchar(256) NOT NULL,
			StoreCode nvarchar(64) NOT NULL,
			RecipientEmail nvarchar(256) NOT NULL,
			RecipientKey nvarchar(256) NOT NULL,
			RecipientRole nvarchar(64) NULL,
			Status nvarchar(16) NOT NULL,
			AttemptCount int NOT NULL,
			MaxAttempts int NOT NULL,
			ClaimToken nvarchar(64) NULL,
			CreatedAtUtc datetime2 NOT NULL,
			UpdatedAtUtc datetime2 NOT NULL,
			SentAtUtc datetime2 NULL,
			LockedUntilUtc datetime2 NULL,
			LastError nvarchar(2000) NULL,
			CONSTRAINT PK_NotificationOutboxRecipient PRIMARY KEY (Id),
			CONSTRAINT FK_NotificationOutboxRecipient_NotificationOutbox_NotificationOutboxId
				FOREIGN KEY (NotificationOutboxId)
				REFERENCES dbo.NotificationOutbox (Id)
				ON DELETE NO ACTION
		);

		CREATE UNIQUE INDEX IX_NotificationOutboxRecipient_NotificationOutboxId_RecipientKey
			ON dbo.NotificationOutboxRecipient (NotificationOutboxId, RecipientKey);

		CREATE INDEX IX_NotificationOutboxRecipient_NotificationOutboxId_Status
			ON dbo.NotificationOutboxRecipient (NotificationOutboxId, Status);

		CREATE INDEX IX_NotificationOutboxRecipient_TenantName_StoreCode_Status_LockedUntilUtc
			ON dbo.NotificationOutboxRecipient (TenantName, StoreCode, Status, LockedUntilUtc);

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

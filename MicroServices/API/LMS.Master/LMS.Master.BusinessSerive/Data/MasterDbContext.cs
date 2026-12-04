using LMS.Master.DTO.Entity;
using Microsoft.EntityFrameworkCore;

namespace LMS.Master.BusinessSerive.Data
{
    public class MasterDbContext : DbContext
    {
        public MasterDbContext(DbContextOptions<MasterDbContext> options)
            : base(options)
        {
        }

        public DbSet<CustomerEntity> Customers => Set<CustomerEntity>();
        public DbSet<CustomerPreferenceEntity> CustomerPreferences => Set<CustomerPreferenceEntity>();
        public DbSet<PricingRulesEntity> PricingRules => Set<PricingRulesEntity>();
        public DbSet<PaymentSettingsEntity> PaymentSettings => Set<PaymentSettingsEntity>();
        public DbSet<TaxInvoiceSettingsEntity> TaxInvoiceSettings => Set<TaxInvoiceSettingsEntity>();
        public DbSet<TaxInvoiceComponentEntity> TaxInvoiceComponents => Set<TaxInvoiceComponentEntity>();
        public DbSet<BarcodeTagSettingsEntity> BarcodeTagSettings => Set<BarcodeTagSettingsEntity>();
        public DbSet<WorkflowStatusEntity> WorkflowStatuses => Set<WorkflowStatusEntity>();
        public DbSet<CustomerAdvanceEntity> CustomerAdvances => Set<CustomerAdvanceEntity>();
        public DbSet<LaundryOrderEntity> LaundryOrders => Set<LaundryOrderEntity>();
        public DbSet<LaundryOrderTaxLineEntity> LaundryOrderTaxLines => Set<LaundryOrderTaxLineEntity>();
        public DbSet<LaundryOrderTopUpEntity> LaundryOrderTopUps => Set<LaundryOrderTopUpEntity>();
        public DbSet<LaundryOrderItemEntity> LaundryOrderItems => Set<LaundryOrderItemEntity>();
        public DbSet<LaundryItemPriceEntity> LaundryItemPrices => Set<LaundryItemPriceEntity>();
        public DbSet<TopUpServiceMasterEntity> TopUpServiceMasters => Set<TopUpServiceMasterEntity>();
        public DbSet<TopUpServiceApplicabilityEntity> TopUpServiceApplicabilities => Set<TopUpServiceApplicabilityEntity>();
        public DbSet<StoreServiceMasterEntity> StoreServiceMasters => Set<StoreServiceMasterEntity>();
        public DbSet<StoreItemMasterEntity> StoreItemMasters => Set<StoreItemMasterEntity>();
        public DbSet<TenantIntegrationSettingsEntity> TenantIntegrationSettings => Set<TenantIntegrationSettingsEntity>();
        public DbSet<PaymentTransactionsEntity> PaymentTransactions => Set<PaymentTransactionsEntity>();
        public DbSet<NotificationOutboxEntity> NotificationOutbox => Set<NotificationOutboxEntity>();
        public DbSet<NotificationOutboxRecipientEntity> NotificationOutboxRecipients => Set<NotificationOutboxRecipientEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<CustomerEntity>(entity =>
            {
                entity.ToTable("Customers");
                entity.Property(x => x.CustomerName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.Address).HasMaxLength(512).IsRequired();
                // MembershipId removed system-wide
                entity.Property(x => x.BarCode).HasMaxLength(64);
                entity.Property(x => x.PhoneNumber).HasMaxLength(32);
                entity.Property(x => x.Email).HasMaxLength(256);
                entity.Property(x => x.StoreCode).HasMaxLength(64);
                entity.Property(x => x.TenantName).HasMaxLength(256);
                entity.Property(x => x.CustCode).HasMaxLength(64);

                entity.HasIndex(x => x.CustomerName).IsUnique();
                entity.HasIndex(x => x.CustCode).IsUnique();
            });

            modelBuilder.Entity<NotificationOutboxRecipientEntity>(entity =>
            {
                entity.ToTable("NotificationOutboxRecipient");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.RecipientEmail).HasMaxLength(256).IsRequired();
                entity.Property(x => x.RecipientKey).HasMaxLength(256).IsRequired();
                entity.Property(x => x.RecipientRole).HasMaxLength(64);
                entity.Property(x => x.Status).HasMaxLength(16).IsRequired();
                entity.Property(x => x.ClaimToken).HasMaxLength(64);
                entity.Property(x => x.LastError).HasMaxLength(2000);
                entity.HasOne<NotificationOutboxEntity>()
                    .WithMany()
                    .HasForeignKey(x => x.NotificationOutboxId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasIndex(x => new { x.NotificationOutboxId, x.RecipientKey }).IsUnique();
                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.Status, x.LockedUntilUtc });
                entity.HasIndex(x => new { x.NotificationOutboxId, x.Status });
            });

            modelBuilder.Entity<NotificationOutboxEntity>(entity =>
            {
                entity.ToTable("NotificationOutbox");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.OrderNo).HasMaxLength(64).IsRequired();
                entity.Property(x => x.NotificationType).HasMaxLength(64).IsRequired();
                entity.Property(x => x.IdempotencyKey).HasMaxLength(256).IsRequired();
                entity.Property(x => x.Status).HasMaxLength(16).IsRequired();
                entity.Property(x => x.ClaimToken).HasMaxLength(64);
                entity.Property(x => x.LastError).HasMaxLength(2000);
                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.OrderNo, x.NotificationType }).IsUnique();
                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.Status, x.LockedUntilUtc });
            });

            modelBuilder.Entity<CustomerPreferenceEntity>(entity =>
            {
                entity.ToTable("CustomerPreferences");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.DefaultServiceType).HasMaxLength(64);
                entity.Property(x => x.DefaultPaymentMode).HasMaxLength(64);
                entity.Property(x => x.DefaultStarchLevel).HasMaxLength(32);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode }).IsUnique();
            });

            modelBuilder.Entity<PricingRulesEntity>(entity =>
            {
                entity.ToTable("PricingRules");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ExpressSurchargePercent).HasColumnType("decimal(5,2)");
                entity.Property(x => x.MinimumOrderAmount).HasColumnType("decimal(18,2)");
                entity.Property(x => x.Notes).HasMaxLength(300);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode }).IsUnique();
            });

            modelBuilder.Entity<PaymentSettingsEntity>(entity =>
            {
                entity.ToTable("PaymentSettings");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.DefaultPaymentMode).HasMaxLength(32);
                entity.Property(x => x.CreditLimitAmount).HasColumnType("decimal(18,2)");
                entity.Property(x => x.Notes).HasMaxLength(300);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode }).IsUnique();
            });

            modelBuilder.Entity<TaxInvoiceSettingsEntity>(entity =>
            {
                entity.ToTable("TaxInvoiceSettings");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.GstPercent).HasColumnType("decimal(5,2)");
                entity.Property(x => x.TaxMode).HasMaxLength(24);
                entity.Property(x => x.CountryCode).HasMaxLength(8);
                entity.Property(x => x.CurrencyCode).HasMaxLength(8);
                entity.Property(x => x.InvoicePrefix).HasMaxLength(16);
                entity.Property(x => x.Notes).HasMaxLength(300);
                entity.Property(x => x.RowVersion).IsRowVersion().IsConcurrencyToken();

                entity.HasIndex(x => new { x.TenantName, x.StoreCode }).IsUnique();
            });

            modelBuilder.Entity<TaxInvoiceComponentEntity>(entity =>
            {
                entity.ToTable("TaxInvoiceComponents");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.Code).HasMaxLength(32).IsRequired();
                entity.Property(x => x.DisplayName).HasMaxLength(128).IsRequired();
                entity.Property(x => x.RatePercent).HasColumnType("decimal(5,2)");
                entity.Property(x => x.Jurisdiction).HasMaxLength(64);
                entity.Property<string>("JurisdictionNormalizedKey")
                    .HasMaxLength(64)
                    .HasComputedColumnSql("COALESCE(NULLIF(LTRIM(RTRIM([Jurisdiction])),N''),N'__NULL__')", stored: true);
                entity.Property(x => x.RowVersion).IsRowVersion().IsConcurrencyToken();

                entity.HasOne(x => x.TaxInvoiceSettings)
                    .WithMany(x => x.Components)
                    .HasForeignKey(x => x.TaxInvoiceSettingsId)
                    .OnDelete(DeleteBehavior.NoAction);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.IsActive });
                entity.HasIndex(x => new { x.TaxInvoiceSettingsId, x.Code, x.IsActive });
                entity.HasIndex("TenantName", "StoreCode", "Code", "Priority", "JurisdictionNormalizedKey")
                    .IsUnique()
                    .HasFilter("[IsActive] = 1");
            });

            modelBuilder.Entity<BarcodeTagSettingsEntity>(entity =>
            {
                entity.ToTable("BarcodeTagSettings");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.TagPrefix).HasMaxLength(16);
                entity.Property(x => x.Notes).HasMaxLength(300);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode }).IsUnique();
            });

            modelBuilder.Entity<WorkflowStatusEntity>(entity =>
            {
                entity.ToTable("WorkflowStatuses");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.StatusName).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ColorCode).HasMaxLength(16);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.StatusName }).IsUnique();
            });

            modelBuilder.Entity<TenantIntegrationSettingsEntity>(entity =>
            {
                entity.ToTable("TenantIntegrationSettings");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.Category).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ProviderKey).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ProviderDisplayName).HasMaxLength(128);
                entity.Property(x => x.EncryptedSettingsJson).HasColumnType("nvarchar(max)");
                entity.Property(x => x.LastTestStatus).HasMaxLength(32);
                entity.Property(x => x.LastTestMessage).HasMaxLength(512);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.Category, x.ProviderKey }).IsUnique();
            });

            modelBuilder.Entity<CustomerAdvanceEntity>(entity =>
            {
                entity.ToTable("CustomerAdvances");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.CustCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.TransactionType).HasMaxLength(32).IsRequired();
                entity.Property(x => x.Notes).HasMaxLength(500);
                entity.Property(x => x.AdvanceAmount).HasColumnType("decimal(18,2)");

                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.CustCode });
            });

            modelBuilder.Entity<LaundryOrderEntity>(entity =>
            {
                entity.ToTable("LaundryOrders");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.CustCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.CustomerName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.OrderNo).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ServiceType).HasMaxLength(64).IsRequired();
                entity.Property(x => x.OrderMode).HasMaxLength(16).IsRequired();
                entity.Property(x => x.PaymentMode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.Notes).HasMaxLength(500);
                entity.Property(x => x.WeightInKg).HasColumnType("decimal(18,3)");
                entity.Property(x => x.RatePerKg).HasColumnType("decimal(18,2)");
                entity.Property(x => x.OrderAmount).HasColumnType("decimal(18,2)");
                entity.Property(x => x.SubTotal).HasColumnType("decimal(18,2)");
                entity.Property(x => x.TaxPercent).HasColumnType("decimal(5,2)");
                entity.Property(x => x.TaxAmount).HasColumnType("decimal(18,2)");
                entity.Property(x => x.CgstAmount).HasColumnType("decimal(18,2)");
                entity.Property(x => x.SgstAmount).HasColumnType("decimal(18,2)");
                entity.Property(x => x.TotalAmount).HasColumnType("decimal(18,2)");
                entity.Property(x => x.InvoiceNo).HasMaxLength(32);
                entity.Property(x => x.Status).HasMaxLength(64);
                entity.Property(x => x.AdvanceUsed).HasColumnType("decimal(18,2)");
                entity.Property(x => x.PaidNow).HasPrecision(18, 2);
                entity.Property(x => x.PendingAmount).HasPrecision(18, 2);
                entity.Property(x => x.NetPayable).HasColumnType("decimal(18,2)");

                entity.HasIndex(x => x.OrderNo).IsUnique();
                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.CustCode });
            });

            modelBuilder.Entity<LaundryOrderTaxLineEntity>(entity =>
            {
                entity.ToTable("LaundryOrderTaxLines");
                entity.HasKey(x => x.Id);

                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.OrderNo).HasMaxLength(64).IsRequired();
                entity.Property(x => x.TaxMode).HasMaxLength(24).IsRequired();
                entity.Property(x => x.CurrencyCode).HasMaxLength(8).IsRequired();
                entity.Property(x => x.ComponentCode).HasMaxLength(32).IsRequired();
                entity.Property(x => x.ComponentDisplayName).HasMaxLength(128).IsRequired();
                entity.Property(x => x.Jurisdiction).HasMaxLength(64);
                entity.Property(x => x.RatePercent).HasColumnType("decimal(9,4)");
                entity.Property(x => x.TaxableBaseAmount).HasColumnType("decimal(18,4)");
                entity.Property(x => x.TaxAmount).HasColumnType("decimal(18,2)");

                entity.HasOne<LaundryOrderEntity>()
                    .WithMany()
                    .HasForeignKey(x => x.LaundryOrderId)
                    .OnDelete(DeleteBehavior.NoAction);

                entity.HasIndex(x => new { x.LaundryOrderId, x.LineNo });
                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.OrderNo, x.LineNo });
            });

            modelBuilder.Entity<LaundryOrderItemEntity>(entity =>
            {
                entity.ToTable("LaundryOrderItems");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.OrderNo).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ServiceType).HasMaxLength(64);
                entity.Property(x => x.Category).HasMaxLength(64);
                entity.Property(x => x.ItemName).HasMaxLength(128);
                entity.Property(x => x.UnitPrice).HasColumnType("decimal(18,2)");
                entity.Property(x => x.TagNo).HasMaxLength(32);
                entity.Property(x => x.BrandName).HasMaxLength(64);
                entity.Property(x => x.PrimaryColor).HasMaxLength(32);
                entity.Property(x => x.SecondaryColor).HasMaxLength(32);
                entity.Property(x => x.Pattern).HasMaxLength(32);
                entity.Property(x => x.ExistingDefects).HasMaxLength(1024);
                entity.Property(x => x.DefectRemarks).HasMaxLength(512);
                entity.Property(x => x.SpecialInstructions).HasMaxLength(512);

                entity.HasIndex(x => x.OrderNo);
                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.TagNo });
            });

            modelBuilder.Entity<LaundryOrderTopUpEntity>(entity =>
            {
                entity.ToTable("LaundryOrderTopUps");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.OrderNo).HasMaxLength(64).IsRequired();
                entity.Property(x => x.TopUpName).HasMaxLength(128).IsRequired();
                entity.Property(x => x.ChargeType).HasMaxLength(32).IsRequired();
                entity.Property(x => x.ServiceType).HasMaxLength(64);
                entity.Property(x => x.Category).HasMaxLength(64);
                entity.Property(x => x.ItemName).HasMaxLength(128);
                entity.Property(x => x.AppliedQuantity).HasColumnType("decimal(18,3)");
                entity.Property(x => x.UnitPriceSnapshot).HasColumnType("decimal(18,2)");
                entity.Property(x => x.LineAmountSnapshot).HasColumnType("decimal(18,2)");

                entity.HasOne<LaundryOrderEntity>()
                    .WithMany()
                    .HasForeignKey(x => x.LaundryOrderId)
                    .OnDelete(DeleteBehavior.NoAction);

                entity.HasIndex(x => new { x.LaundryOrderId, x.LineNo });
                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.OrderNo, x.LineNo });
            });

            modelBuilder.Entity<LaundryItemPriceEntity>(entity =>
            {
                entity.ToTable("LaundryItemPrices");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ServiceType).HasMaxLength(64).IsRequired();
                entity.Property(x => x.Category).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ItemName).HasMaxLength(128).IsRequired();
                entity.Property(x => x.ImagePath).HasMaxLength(512);
                entity.Property(x => x.UnitPrice).HasColumnType("decimal(18,2)");

                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.ServiceType, x.Category, x.ItemName }).IsUnique();
            });

            modelBuilder.Entity<TopUpServiceMasterEntity>(entity =>
            {
                entity.ToTable("TopUpServiceMaster");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.TopUpName).HasMaxLength(128).IsRequired();
                entity.Property(x => x.ChargeType).HasMaxLength(32).IsRequired();
                entity.Property(x => x.UnitPrice).HasColumnType("decimal(18,2)");
                entity.Property(x => x.Description).HasMaxLength(256);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.TopUpName }).IsUnique();
                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.IsActive, x.IsArchived });
            });

            modelBuilder.Entity<TopUpServiceApplicabilityEntity>(entity =>
            {
                entity.ToTable("TopUpServiceApplicability");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ServiceType).HasMaxLength(64);
                entity.Property(x => x.Category).HasMaxLength(64);
                entity.Property(x => x.ItemName).HasMaxLength(128);

                entity.HasOne<TopUpServiceMasterEntity>()
                    .WithMany()
                    .HasForeignKey(x => x.TopUpServiceMasterId)
                    .OnDelete(DeleteBehavior.NoAction);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.TopUpServiceMasterId, x.ServiceType, x.Category, x.ItemName }).IsUnique();
                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.IsActive });
            });

            modelBuilder.Entity<StoreServiceMasterEntity>(entity =>
            {
                entity.ToTable("StoreServiceMaster");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.MasterType).HasMaxLength(32).IsRequired();
                entity.Property(x => x.Name).HasMaxLength(128).IsRequired();
                entity.Property(x => x.Description).HasMaxLength(256);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.MasterType, x.Name }).IsUnique();
            });

            modelBuilder.Entity<StoreItemMasterEntity>(entity =>
            {
                entity.ToTable("StoreItemMaster");
                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ServiceType).HasMaxLength(64).IsRequired();
                entity.Property(x => x.Category).HasMaxLength(64).IsRequired();
                entity.Property(x => x.ItemName).HasMaxLength(128).IsRequired();
                entity.Property(x => x.Description).HasMaxLength(256);
                entity.Property(x => x.ImagePath).HasMaxLength(512);

                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.ServiceType, x.Category, x.ItemName }).IsUnique();
            });

            modelBuilder.Entity<PaymentTransactionsEntity>(entity =>
            {
                entity.ToTable("PaymentTransactions");
                entity.HasKey(x => x.Id);

                entity.Property(x => x.TenantName).HasMaxLength(256).IsRequired();
                entity.Property(x => x.StoreCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.OrderNo).HasMaxLength(64).IsRequired();
                entity.Property(x => x.InvoiceNo).HasMaxLength(32);
                entity.Property(x => x.CustCode).HasMaxLength(64).IsRequired();
                entity.Property(x => x.GatewayProvider).HasMaxLength(32).IsRequired();
                entity.Property(x => x.ClientRequestId).HasMaxLength(64).IsRequired();
                entity.Property(x => x.GatewayOrderId).HasMaxLength(64);
                entity.Property(x => x.GatewayPaymentId).HasMaxLength(64);
                entity.Property(x => x.GatewaySignature).HasMaxLength(512);
                entity.Property(x => x.Currency).HasMaxLength(8).HasDefaultValue("INR").IsRequired();
                entity.Property(x => x.AmountRequested).HasColumnType("decimal(18,2)");
                entity.Property(x => x.AmountAuthorized).HasColumnType("decimal(18,2)");
                entity.Property(x => x.AmountCaptured).HasColumnType("decimal(18,2)");
                entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
                entity.Property(x => x.FailureCode).HasMaxLength(64);
                entity.Property(x => x.FailureReason).HasMaxLength(512);
                entity.Property(x => x.RowVersion).IsRowVersion().IsConcurrencyToken();

                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.OrderNo });
                entity.HasIndex(x => new { x.TenantName, x.StoreCode, x.ClientRequestId }).IsUnique();
                entity.HasIndex(x => x.GatewayOrderId)
                    .IsUnique()
                    .HasFilter("[GatewayOrderId] IS NOT NULL");
            });
        }
    }
}

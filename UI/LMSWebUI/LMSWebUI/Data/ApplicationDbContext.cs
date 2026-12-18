using LMSWebUI.Models;
using LMSWebUI.Models.AI;
using LMSWebUI.Models.Customer;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LMSWebUI.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<OrderActionAuditLog> OrderActionAuditLogs { get; set; }
        public DbSet<AiDocument> AiDocuments { get; set; }
        public DbSet<AiDocumentChunk> AiDocumentChunks { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<AiDocument>(entity =>
            {
                entity.ToTable("AiDocuments");
                entity.HasKey(document => document.Id);
                entity.Property(document => document.Id).HasMaxLength(32);
                entity.Property(document => document.TenantId).HasMaxLength(128).IsRequired();
                entity.Property(document => document.OriginalFileName).HasMaxLength(260).IsRequired();
                entity.Property(document => document.StoredFileName).HasMaxLength(100).IsRequired();
                entity.Property(document => document.ContentType).HasMaxLength(128).IsRequired();
                entity.Property(document => document.Extension).HasMaxLength(10).IsRequired();
                entity.Property(document => document.TenantName).HasMaxLength(256);
                entity.Property(document => document.UploadedByUserId).HasMaxLength(450);
                entity.Property(document => document.Status).HasMaxLength(32).IsRequired();
                entity.HasIndex(document => new { document.TenantId, document.CreatedUtc });
            });

            modelBuilder.Entity<AiDocumentChunk>(entity =>
            {
                entity.ToTable("AiDocumentChunks");
                entity.HasKey(chunk => chunk.Id);
                entity.Property(chunk => chunk.AiDocumentId).HasMaxLength(32).IsRequired();
                entity.Property(chunk => chunk.TenantId).HasMaxLength(128).IsRequired();
                entity.Property(chunk => chunk.Text).HasColumnType("nvarchar(max)").IsRequired();
                entity.Property(chunk => chunk.EmbeddingStatus).HasMaxLength(32).IsRequired();
                entity.Property(chunk => chunk.EmbeddingJson).HasColumnType("nvarchar(max)");
                entity.HasIndex(chunk => new { chunk.AiDocumentId, chunk.Sequence }).IsUnique();
                entity.HasIndex(chunk => new { chunk.TenantId, chunk.EmbeddingStatus });
                entity.HasOne(chunk => chunk.Document)
                    .WithMany(document => document.Chunks)
                    .HasForeignKey(chunk => chunk.AiDocumentId)
                    .OnDelete(DeleteBehavior.Cascade);
            });
        }
    }
}

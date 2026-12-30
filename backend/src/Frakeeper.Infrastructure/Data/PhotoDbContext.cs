using System.Text.Json;
using Frakeeper.Domain.Layout;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Frakeeper.Infrastructure.Data;

public sealed partial class PhotoDbContext(DbContextOptions<PhotoDbContext> options) : DbContext(options)
{
    public DbSet<ImportBatch> Batches => Set<ImportBatch>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<WorkItem> Jobs => Set<WorkItem>();
    public DbSet<StoredFile> Files => Set<StoredFile>();
    public DbSet<FileLocation> Locations => Set<FileLocation>();
    public DbSet<Capture> Captures => Set<Capture>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<WatchPolicy> Watches => Set<WatchPolicy>();
    public DbSet<LibraryState> Settings => Set<LibraryState>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        var facts = new ValueConverter<MediaFacts, string>(
            x => JsonSerializer.Serialize(x, JsonSerializerOptions.Default),
            x => JsonSerializer.Deserialize<MediaFacts>(x, JsonSerializerOptions.Default)!);

        builder.Entity<ImportBatch>().HasIndex(x => x.RequestId).IsUnique();
        builder.Entity<ImportBatch>().Property(x => x.Version).IsConcurrencyToken();
        builder.Entity<Receipt>(r =>
        {
            r.Property(x => x.Facts).HasConversion(facts);
            r.HasIndex(x => new { x.SourceId, x.Path, x.Modified, x.Bytes });
            r.HasIndex(x => new { x.SourceId, x.FamilyKey, x.BatchId });
            r.HasIndex(x => new { x.BatchId, x.State });
            r.HasIndex(x => new { x.BatchId, x.CaptureId });
        });
        builder.Entity<WorkItem>(j =>
        {
            j.HasIndex(x => new { x.State, x.Due, x.Id });
            j.HasIndex(x => new { x.State, x.LeaseUntil });
            j.HasIndex(x => new { x.Kind, x.ReceiptId }).IsUnique().HasFilter("ReceiptId IS NOT NULL");
            j.Property(x => x.LeaseOwner).IsConcurrencyToken();
        });
        builder.Entity<StoredFile>(f =>
        {
            f.Property(x => x.Facts).HasConversion(facts);
            f.HasIndex(x => x.Hash).IsUnique();
        });
        builder.Entity<FileLocation>(location =>
        {
            location.HasIndex(x => x.Key).IsUnique().HasFilter("SourceId IS NULL");
            location.HasIndex(x => x.FileId).IsUnique().HasFilter("SourceId IS NULL");
            location.HasIndex(x => new { x.SourceId, x.Path, x.FileId }).IsUnique();
        });
        builder.Entity<Capture>(c =>
        {
            c.Property(x => x.Facts).HasConversion(facts);
            c.Property(x => x.Version).IsConcurrencyToken();
            c.HasIndex(x => new { x.StemKey, x.Day });
            c.HasIndex(x => new { x.CaptureTicks, x.Id });
            c.HasIndex(x => new { x.Day, x.CaptureTicks, x.Id });
            c.HasIndex(x => x.Camera);
        });
        builder.Entity<Asset>().HasIndex(x => new { x.CaptureId, x.FileId }).IsUnique();
        builder.Entity<WatchPolicy>().HasKey(x => x.SourceId);
        builder.Entity<LibraryState>().HasData(new LibraryState());
        ConfigureReview(builder);
    }

    partial void ConfigureReview(ModelBuilder builder);
}

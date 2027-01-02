using Frakeeper.Domain.Review;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Data;

public sealed partial class Capture
{
    public Verdict? OwnerVerdict { get; set; }
    public Verdict Suggested { get; set; } = Verdict.Review;
    public string Reasons { get; set; } = "needsReview";
    public int? Score { get; set; }
    public int Stars { get; set; }
    public long? PrimaryAssetId { get; set; }
    public long? DisplayAssetId { get; set; }
    public List<CaptureTag> Tags { get; } = [];
    public long? GroupId { get; set; }
    public ShotGroup? Group { get; set; }
    public bool BlockAutomaticGroup { get; set; }
}

public sealed class CaptureTag
{
    public long CaptureId { get; set; }
    public required Capture Capture { get; set; }
    public required string Name { get; set; }
}

public sealed class Analysis
{
    public long FileId { get; set; }
    public required StoredFile File { get; set; }
    public required string Fingerprint { get; set; }
    public double Sharpness { get; set; }
    public double Clipping { get; set; }
    public int Score { get; set; }
}

public sealed class ShotGroup
{
    public long Id { get; set; }
    public GroupKind Kind { get; set; }
    public long? SuggestedId { get; set; }
    public long? LeaderId { get; set; }
    public bool Manual { get; set; }
    public List<Capture> Members { get; } = [];
}

public sealed class Variant
{
    public long Id { get; set; }
    public long LeftId { get; set; }
    public long RightId { get; set; }
    public RelationState State { get; set; }
}

public sealed class Decision
{
    public long Id { get; set; }
    public long CaptureId { get; set; }
    public required string Before { get; set; }
    public long At { get; set; }
    public bool ChangedLeader { get; set; }
    public bool Undone { get; set; }
}

public sealed class Album
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public long Version { get; set; } = 1;
    public long? CoverId { get; set; }
    public Guid? ShareId { get; set; }
    public string? SharePasswordHash { get; set; }
    public bool ShareVideos { get; set; }
    public List<AlbumItem> Items { get; } = [];
}

public sealed class AlbumItem
{
    public long AlbumId { get; set; }
    public required Album Album { get; set; }
    public long CaptureId { get; set; }
    public long? AssetId { get; set; }
    public int Position { get; set; }
}

public sealed partial class PhotoDbContext
{
    public DbSet<Analysis> Analyses => Set<Analysis>();
    public DbSet<ShotGroup> Groups => Set<ShotGroup>();
    public DbSet<CaptureTag> Tags => Set<CaptureTag>();
    public DbSet<Variant> Variants => Set<Variant>();
    public DbSet<Decision> Decisions => Set<Decision>();
    public DbSet<Album> Albums => Set<Album>();
    public DbSet<AlbumItem> AlbumItems => Set<AlbumItem>();

    partial void ConfigureReview(ModelBuilder builder)
    {
        builder.Entity<Analysis>(a =>
        {
            a.HasKey(x => x.FileId);
            a.HasOne(x => x.File).WithOne().HasForeignKey<Analysis>(x => x.FileId);
        });
        builder.Entity<Capture>(c =>
        {
            c.HasOne(x => x.Group).WithMany(g => g.Members).OnDelete(DeleteBehavior.SetNull);
            c.HasIndex(x => new { x.GroupId, x.CaptureTicks });
            c.HasIndex(x => new { x.OwnerVerdict, x.Suggested });
        });
        builder.Entity<CaptureTag>(t =>
        {
            t.HasKey(x => new { x.CaptureId, x.Name });
            t.HasIndex(x => x.Name);
        });
        builder.Entity<Variant>(r =>
        {
            r.HasIndex(x => new { x.LeftId, x.RightId }).IsUnique();
            r.HasOne<Capture>().WithMany().HasForeignKey(x => x.LeftId);
            r.HasOne<Capture>().WithMany().HasForeignKey(x => x.RightId);
        });
        builder.Entity<Decision>(d =>
        {
            d.HasOne<Capture>().WithMany().HasForeignKey(x => x.CaptureId);
            d.HasIndex(x => new { x.CaptureId, x.Undone, x.Id });
        });
        builder.Entity<Album>(a =>
        {
            a.HasIndex(x => x.ShareId).IsUnique();
            a.Property(x => x.Version).IsConcurrencyToken();
            a.HasOne<Capture>().WithMany().HasForeignKey(x => x.CoverId);
        });
        builder.Entity<AlbumItem>(item =>
        {
            item.HasKey(x => new { x.AlbumId, x.CaptureId });
            item.HasOne<Capture>().WithMany().HasForeignKey(x => x.CaptureId);
            item.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId);
            item.HasIndex(x => new { x.AlbumId, x.Position });
        });
    }
}

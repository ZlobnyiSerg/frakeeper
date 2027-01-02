using Frakeeper.Application.Import;
using Frakeeper.Domain.Layout;

namespace Frakeeper.Infrastructure.Data;

public enum ReceiptState { Waiting, Committed, Done, Skipped, Failed }
public enum JobState { Waiting, Running, Done, Failed }
public enum WorkKind { Import, Analyze, Verify, Snapshot, Regroup }

public sealed class ImportBatch
{
    public long Id { get; set; }
    public Guid RequestId { get; set; }
    public Guid PlanId { get; set; }
    public required string SourceId { get; set; }
    public required string Folder { get; set; }
    public ImportMode Mode { get; set; }
    public long Created { get; set; }
    public bool Automatic { get; set; }
    public bool BackupRequired { get; set; }
    public string? ObjectStoreId { get; set; }
    public BatchState State { get; set; }
    public int Total { get; set; }
    public int Done { get; set; }
    public int Added { get; set; }
    public int Duplicates { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public long Version { get; set; } = 1;
}

// A receipt is also the durable copy intent. It survives the gap between a rename and a DB commit.
public sealed class Receipt
{
    public long Id { get; set; }
    public required ImportBatch Batch { get; set; }
    public long BatchId { get; set; }
    public required string SourceId { get; set; }
    public required string Path { get; set; }
    public required string FamilyKey { get; set; }
    public long Modified { get; set; }
    public long Bytes { get; set; }
    public MediaKind? Kind { get; set; }
    public string? Hash { get; set; }
    public MediaFacts Facts { get; set; } = new();
    public string? Destination { get; set; }
    public string? IntendedPath { get; set; }
    public Guid Nonce { get; set; } = Guid.NewGuid();
    public ReceiptState State { get; set; }
    public string? Issue { get; set; }
    public bool Duplicate { get; set; }
    public bool Cleaned { get; set; }
    public long? FileId { get; set; }
    public StoredFile? File { get; set; }
    public long? CaptureId { get; set; }
    public Capture? Capture { get; set; }
}

public sealed class WorkItem
{
    public long Id { get; set; }
    public WorkKind Kind { get; set; }
    public Receipt? Receipt { get; set; }
    public long? ReceiptId { get; set; }
    public StoredFile? File { get; set; }
    public long? FileId { get; set; }
    public JobState State { get; set; }
    public long Due { get; set; }
    public long LeaseUntil { get; set; }
    public Guid LeaseOwner { get; set; }
    public int Attempts { get; set; }
    public string? Issue { get; set; }
    public int Revision { get; set; }
}

public sealed class StoredFile
{
    public long Id { get; set; }
    public required string Hash { get; set; }
    public long Bytes { get; set; }
    public required string OriginalName { get; set; }
    public MediaKind Kind { get; set; }
    public MediaFacts Facts { get; set; } = new();
    public List<FileLocation> Locations { get; } = [];
    public ReplicaState Replica { get; set; }
    public long? VerifiedAt { get; set; }
    public string? Issue { get; set; }
    public bool HasPreview { get; set; }
    public int AnalysisRevision { get; set; }
}

public sealed class FileLocation
{
    public long Id { get; set; }
    public long FileId { get; set; }
    public required StoredFile File { get; set; }
    // Managed locations have no SourceId. Only S3 locations carry a store identity.
    public string? SourceId { get; set; }
    public string? ObjectStoreId { get; set; }
    public required string Path { get; set; }
    public required string Key { get; set; }
    public long Modified { get; set; }
}

public sealed partial class Capture
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public required string StemKey { get; set; }
    public string? Captured { get; set; }
    public string? Day { get; set; }
    public long CaptureTicks { get; set; }
    public string? Camera { get; set; }
    public string? Lens { get; set; }
    public double? FocalLength { get; set; }
    public MediaFacts Facts { get; set; } = new();
    public long Version { get; set; } = 1;
    public List<Asset> Assets { get; } = [];
}

public sealed class Asset
{
    public long Id { get; set; }
    public long CaptureId { get; set; }
    public required Capture Capture { get; set; }
    public long FileId { get; set; }
    public required StoredFile File { get; set; }
}

public sealed class WatchPolicy
{
    public required string SourceId { get; set; }
    public bool Enabled { get; set; }
    public ImportMode Mode { get; set; }
    public long? LastScan { get; set; }
    public string? Issue { get; set; }
}

public sealed class LibraryState
{
    public int Id { get; set; } = 1;
    public double BurstGapSeconds { get; set; } = 2;
    public long? SnapshotAt { get; set; }
    public string? BackupIssue { get; set; }
}

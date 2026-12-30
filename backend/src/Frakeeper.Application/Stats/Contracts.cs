namespace Frakeeper.Application.Stats;

/// <summary>An aggregate with an explicit count of shots.</summary>
public sealed record Bucket(string Name, int Count);

/// <summary>Managed file replicas and the last catalogue snapshot.</summary>
public sealed record BackupResponse(bool Configured, bool Online, int Verified, int Issues,
    DateTimeOffset? LastSnapshotAt, string? Issue);

/// <summary>Unique file totals, distinct photo counts and recent job state.</summary>
public sealed record StatsResponse(int Captures, int Files, long Bytes, int Duplicates, int Pending, int Failed,
    int Selected, int Manual, int Groups, int Undated, Bucket[] Cameras, Bucket[] FocalLengths, string[] Tags,
    BackupResponse Backup);

/// <summary>Local grouping preferences.</summary>
public sealed record SettingsResponse(double BurstGapSeconds);

public interface IOverview
{
    Task<SettingsResponse> ReadAsync(CancellationToken ct);
    Task<SettingsResponse> UpdateAsync(double seconds, CancellationToken ct);
    Task<StatsResponse> StatsAsync(CancellationToken ct);
}

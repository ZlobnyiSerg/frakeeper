using Frakeeper.Application.Sources;
using Frakeeper.Domain.Layout;

namespace Frakeeper.Application.Import;

public enum BatchState { Queued, Running, Completed, Failed }
public enum ReplicaState { None, Pending, Verified, Missing, Offline, Damaged }

/// <summary>One actionable intake problem using a relative path.</summary>
public sealed record ImportIssue(string Path, string Code);

/// <summary>Persistent counters for one batch. Captures count distinct shots touched by this batch.</summary>
public sealed record BatchResponse(long Id, string SourceId, string Path, ImportMode Mode, BatchState State,
    DateTimeOffset CreatedAt, int Total, int Done, int Added, int Duplicates, int Skipped, int Failed,
    int Captures, IReadOnlyList<ImportIssue> Issues, long Version);

public interface IImports
{
    Task<BatchResponse> StartAsync(Guid token, Guid requestId, CancellationToken ct);
    Task<IReadOnlyList<BatchResponse>> ListAsync(CancellationToken ct);
    Task<BatchResponse> GetAsync(long id, CancellationToken ct);
    Task<BatchResponse> RetryAsync(long id, CancellationToken ct);
}

public interface IProgressPublisher
{
    Task PublishAsync(long batchId, long version, CancellationToken ct);
}

public interface IMaintenance
{
    Task ScheduleAsync(bool snapshot, CancellationToken ct);
}

public interface IWatchSettings
{
    Task<IReadOnlyList<SourceResponse>> SourcesAsync(CancellationToken ct);
    Task<SourceResponse> UpdateAsync(string id, bool enabled, ImportMode mode, CancellationToken ct);
}

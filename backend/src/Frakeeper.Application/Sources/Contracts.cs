using Frakeeper.Domain.Layout;

namespace Frakeeper.Application.Sources;

/// <summary>A configured source without exposing its filesystem root.</summary>
public sealed record SourceResponse(string Id, string Name, bool Online, bool Watching, ImportMode Mode,
    bool AllowMove, DateTimeOffset? LastScanAt, string? Issue, bool CopyToS3);

/// <summary>Browsable direct children of an allowed directory.</summary>
public sealed record FolderResponse(string Path, IReadOnlyList<string> Folders);

/// <summary>An intake selected inside a configured root.</summary>
public sealed record Intake(string SourceId, string Path, ImportMode Mode);

public sealed record Candidate(string Path, MediaKind? Kind, long Bytes, long Modified,
    string? Hash, MediaFacts Facts, string? Reason = null);

public sealed record PlanEntry(Candidate File, PlanAction Action, string? Destination);

public sealed record ImportPlan(Intake Intake, IReadOnlyList<PlanEntry> Entries);

public interface ISourceBrowser
{
    FolderResponse Browse(string id, string relative);
    Task<ImportPlan> PreviewAsync(Intake intake, CancellationToken ct);
}

public interface IPlanRegistry
{
    Guid Remember(ImportPlan plan);
    ImportPlan Get(Guid token);
}

public sealed class PlanRegistry(TimeProvider clock) : IPlanRegistry
{
    private readonly Dictionary<Guid, (ImportPlan Plan, DateTimeOffset Expires)> cache = [];
    private readonly Lock gate = new();

    public Guid Remember(ImportPlan plan)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            foreach (var token in cache.Where(pair => pair.Value.Expires <= now).Select(pair => pair.Key).ToList())
                cache.Remove(token);
            if (cache.Count >= 12) cache.Remove(cache.MinBy(pair => pair.Value.Expires).Key);
            var id = Guid.NewGuid();
            cache.Add(id, (plan, now.AddMinutes(30)));
            return id;
        }
    }

    public ImportPlan Get(Guid token)
    {
        lock (gate)
        {
            if (cache.TryGetValue(token, out var item) && clock.GetUtcNow() < item.Expires) return item.Plan;
        }
        throw new LibraryError("planExpired", 409);
    }
}

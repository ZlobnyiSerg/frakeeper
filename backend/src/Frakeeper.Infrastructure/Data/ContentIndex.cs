using Frakeeper.Infrastructure.Sources;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Data;

internal sealed class ContentIndex(IDbContextFactory<PhotoDbContext> factory) : IContentIndex
{
    public async Task<HashSet<string>> ReservedAsync(IEnumerable<string> keys, CancellationToken ct)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        await using var db = await factory.CreateDbContextAsync(ct);
        foreach (var chunk in keys.Distinct().Chunk(400))
            result.UnionWith(await db.Locations.Where(l => l.SourceId == null && chunk.Contains(l.Key))
                .Select(l => l.Key).ToArrayAsync(ct));
        return result;
    }

    public async Task<IReadOnlyDictionary<string, ManagedLocation?>> FindAsync(string[] hashes, CancellationToken ct)
    {
        var known = new Dictionary<string, ManagedLocation?>();
        await using var db = await factory.CreateDbContextAsync(ct);
        foreach (var chunk in hashes.Chunk(400))
        {
            var entries = await db.Files.Where(f => chunk.Contains(f.Hash))
                .Select(f => new { f.Hash, Location = f.Locations.Where(l => l.SourceId == null)
                    .Select(l => new ManagedLocation(l.Path, l.ObjectStoreId)).FirstOrDefault() })
                .ToListAsync(ct);
            foreach (var row in entries) known.Add(row.Hash, row.Location);
        }
        return known;
    }
}

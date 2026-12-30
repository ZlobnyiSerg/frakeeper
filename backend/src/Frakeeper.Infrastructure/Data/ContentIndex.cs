using Frakeeper.Infrastructure.Sources;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Data;

internal sealed class ContentIndex(IDbContextFactory<PhotoDbContext> factory) : IContentIndex
{
    public async Task<IReadOnlyDictionary<string, string?>> FindAsync(string[] hashes, CancellationToken ct)
    {
        var known = new Dictionary<string, string?>();
        await using var db = await factory.CreateDbContextAsync(ct);
        foreach (var chunk in hashes.Chunk(400))
        {
            var entries = await db.Files.Where(f => chunk.Contains(f.Hash))
                .Select(f => new { f.Hash, Path = f.Locations.Where(l => l.SourceId == null).Select(l => l.Path).FirstOrDefault() })
                .ToListAsync(ct);
            foreach (var row in entries) known.Add(row.Hash, row.Path);
        }
        return known;
    }
}

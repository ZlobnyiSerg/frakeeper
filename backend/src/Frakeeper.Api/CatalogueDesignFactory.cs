using Frakeeper.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Frakeeper.Api;

/// <summary>Generate migrations without loading runtime configuration, a private catalogue or its workers.</summary>
public sealed class CatalogueDesignFactory : IDesignTimeDbContextFactory<PhotoDbContext>
{
    public PhotoDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PhotoDbContext>().UseSqlite("Data Source=:memory:").Options);
}

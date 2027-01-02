using Frakeeper.Application.Sources;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Frakeeper.Infrastructure.Media;
using Frakeeper.Infrastructure.Sources;
using Microsoft.Extensions.DependencyInjection;
using Frakeeper.Application.Albums;
using Frakeeper.Application.Stats;
using Frakeeper.Infrastructure.Albums;
using Frakeeper.Infrastructure.Stats;

using Frakeeper.Application.Review;
using Frakeeper.Infrastructure.Review;
using Frakeeper.Application.Import;
using Frakeeper.Infrastructure.Import;
using Frakeeper.Infrastructure.Jobs;

namespace Frakeeper.Infrastructure;

public static class LibraryRegistration
{
    public static void AddLibrary(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IPlanRegistry, PlanRegistry>();
        services.AddSingleton<IMediaReader, MediaReader>();
        services.AddSingleton<SourceBrowser>();
        services.AddSingleton<ISourceBrowser>(provider => provider.GetRequiredService<SourceBrowser>());
        services.AddSingleton<WatchEvents>();
        services.AddSingleton<IWatchSettings, Watches>();
        services.AddSingleton<Maintenance>();
        services.AddSingleton<IMaintenance>(provider => provider.GetRequiredService<Maintenance>());
        services.AddSingleton<IJobHandler>(provider => provider.GetRequiredService<Maintenance>());
        services.AddHostedService<WatchWorker>();
        services.AddDbContextFactory<PhotoDbContext>((provider, options) =>
        {
            var storage = provider.GetRequiredService<StorageLayout>();
            options.UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = storage.Database,
                Pooling = false,
                ForeignKeys = true,
                DefaultTimeout = 12
            }.ToString());
        });
        services.AddSingleton<ICatalogueRuntime, CatalogueRuntime>();
        services.AddSingleton<IContentIndex, ContentIndex>();
        services.AddSingleton<IObjectStore, S3ObjectStore>();
        services.AddSingleton<IAlbums, AlbumService>();
        services.AddSingleton<IAlbumLinks, AlbumLinks>();
        services.AddSingleton<IOverview, Overview>();
        services.AddSingleton<ILibrary, Library>();
        services.AddSingleton<IReview, ReviewService>();
        services.AddSingleton<FileAccessService>();
        services.AddSingleton<AnalysisQueue>();
        services.AddSingleton<IPhotoAnalyzer, LocalAnalyzer>();
        services.AddSingleton<IPreviewRenderer, PreviewRenderer>();
        services.AddSingleton<IMediaDelivery, MediaDelivery>();
        services.AddSingleton<IJobHandler, AnalysisJob>();
        services.AddSingleton<IJobHandler, RegroupJob>();
        services.AddSingleton<JobQueue>();
        services.AddSingleton<Imports>();
        services.AddSingleton<IImports>(provider => provider.GetRequiredService<Imports>());
        services.AddSingleton<IVerifiedWriter, VerifiedWriter>();
        services.AddSingleton<IMoveCleanup, MoveCleanup>();
        services.AddSingleton<IReplicaService, ReplicaService>();
        services.AddSingleton<IJobHandler, ImportJob>();
        services.AddHostedService<JobWorker>();
    }
}

using Frakeeper.Api.Endpoints;
using Frakeeper.Api.Hubs;
using Frakeeper.Application.Import;
using Frakeeper.Infrastructure;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Application;
using Frakeeper.Api.Security;
using Frakeeper.Infrastructure.Storage;

if (args.FirstOrDefault() == "restore")
{
    Environment.ExitCode = await Frakeeper.Api.RecoveryCommand.RunAsync(args);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var storage = new StorageLayout(builder.Configuration.GetSection("Frakeeper").Get<LibraryOptions>() ?? new());
storage.ProtectWebRoot(builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot"));
builder.AddLibrarySecurity(storage);
builder.Services.AddLibrary();
builder.Services.AddSignalR();
builder.Services.AddSingleton<IProgressPublisher, ProgressPublisher>();

builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
// Guest URLs are bearer credentials. Do not write request paths to the default access log.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
var app = builder.Build();
var catalogue = app.Services.GetRequiredService<ICatalogueRuntime>();
await catalogue.InitializeAsync(app.Lifetime.ApplicationStopping);
app.UseLibrarySecurity();
app.Use(async (context, next) =>
{
    if (!catalogue.Ready && (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/hubs")))
        throw new LibraryError("catalogueUnavailable", 503);
    await next();
});
if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.MapHealth();
app.MapSession();
app.MapIntake();
app.MapBatches();
app.MapStorage();
app.MapMedia();
app.MapCaptures();
app.MapAlbums();
app.MapSharing();
app.MapOverview();
app.MapHub<ProgressHub>("/hubs/progress", options => options.CloseOnAuthenticationExpiration = true)
    .RequireAuthorization();
if (Directory.Exists(app.Environment.WebRootPath))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapGet("/a/{shareId:guid}", () =>
        TypedResults.PhysicalFile(Path.Combine(app.Environment.WebRootPath, "index.html"), "text/html; charset=utf-8"))
        .ExcludeFromDescription();
}

app.Run();

public partial class Program;

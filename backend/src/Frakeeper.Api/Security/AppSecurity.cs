using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Frakeeper.Api.Middleware;
using Frakeeper.Application;
using Frakeeper.Infrastructure.Storage;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.RateLimiting;

namespace Frakeeper.Api.Security;

internal static class AppSecurity
{
    internal static void AddLibrarySecurity(this WebApplicationBuilder builder, StorageLayout storage)
    {
        var services = builder.Services;
        var gallery = new GalleryOrigin(builder.Configuration["Frakeeper:PublicUrl"]);
        services.AddSingleton(gallery);
        services.AddSingleton<GalleryAccess>();
        services.AddSingleton(storage);
        services.AddSingleton<IOwner, Owner>();
        services.AddSingleton<OwnerSessions>();
        services.AddProblemDetails();
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddOpenApi();
        services.AddValidation();
        services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
        services.PostConfigure<HostFilteringOptions>(options =>
        {
            options.AllowedHosts = ["localhost", "127.0.0.1", "[::1]"];
            if (gallery.Public != null) options.AllowedHosts.Add(gallery.Public.Host);
            options.IncludeFailureMessage = false;
        });
        var keys = StorageLayout.Resolve(storage.State, "keys");
        StorageLayout.CreatePrivate(keys);
        var protection = services.AddDataProtection().SetApplicationName("Frakeeper")
            .PersistKeysToFileSystem(new DirectoryInfo(keys));
        if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = "Frakeeper.Owner";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = OwnerSessions.Lifetime;
            options.SlidingExpiration = false;
            options.Events.OnValidatePrincipal = context =>
            {
                var sessions = context.HttpContext.RequestServices.GetRequiredService<OwnerSessions>();
                if (!sessions.Accepts(context.Principal)) context.RejectPrincipal();
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = 401;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = 403;
                return Task.CompletedTask;
            };
        });
        services.AddAuthorization();
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-Token";
            options.Cookie.Name = "Frakeeper.Token";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.SuppressReadingTokenFromFormBody = true;
        });
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddFixedWindowLimiter("album-password", window =>
            {
                window.Window = TimeSpan.FromMinutes(1);
                window.PermitLimit = 12;
                window.QueueLimit = 0;
            });
            options.AddFixedWindowLimiter("login", window =>
            {
                window.Window = TimeSpan.FromMinutes(1);
                window.PermitLimit = 12;
                window.QueueLimit = 0;
                window.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
            });
        });
    }

    internal static void UseLibrarySecurity(this WebApplication app)
    {
        _ = app.Services.GetRequiredService<IOwner>();
        var gallery = app.Services.GetRequiredService<GalleryOrigin>();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            var path = context.Request.Path;
            if (gallery.GuestHost(context.Request) && !path.StartsWithSegments("/a") &&
                !path.StartsWithSegments("/api/shared") && !path.StartsWithSegments("/assets") && path != "/mark.svg")
            {
                context.Response.StatusCode = 404;
                return;
            }
            if (path.StartsWithSegments("/a") || path.StartsWithSegments("/api/shared"))
            {
                headers["X-Robots-Tag"] = "noindex, nofollow, noarchive";
                headers.CacheControl = "private, no-store";
            }
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; frame-ancestors 'none'; base-uri 'none'";
            if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/hubs"))
                headers.CacheControl = context.Request.Path.StartsWithSegments("/api/session")
                    ? "no-cache, no-store" : "private, no-store";
            await next();
        });
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (request.Path.StartsWithSegments("/hubs") && request.Headers.Origin.Count != 0 &&
                !string.Equals(request.Headers.Origin.ToString(), $"{request.Scheme}://{request.Host}",
                    StringComparison.OrdinalIgnoreCase))
                throw new LibraryError("originDenied", 403);
            if (request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(request.Method)
                && !HttpMethods.IsHead(request.Method) && !HttpMethods.IsOptions(request.Method)
                && context.GetEndpoint() is not null)
            {
                var forgery = context.RequestServices.GetRequiredService<IAntiforgery>();
                if (!await forgery.IsRequestValidAsync(context)) throw new LibraryError("csrf", 403);
            }
            await next();
        });
    }
}

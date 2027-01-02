using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

namespace Frakeeper.Api.Security;

internal sealed class GalleryOrigin(string? address)
{
    public Uri? Public { get; } = Parse(address);

    private static Uri? Parse(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || url.Scheme != "https" ||
            url.UserInfo != "" || url.AbsolutePath != "/" || url.Fragment != "" || url.Query != "" || url.IsLoopback)
            throw new InvalidOperationException("Frakeeper:PublicUrl must be an HTTPS origin dedicated to guest albums.");
        return url;
    }

    public bool GuestHost(HttpRequest request) =>
        string.Equals(Public?.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase);
}

internal sealed class GalleryAccess(IDataProtectionProvider provider, GalleryOrigin origin)
{
    private readonly PasswordHasher<GalleryAccess> hasher = new();
    private readonly ITimeLimitedDataProtector tickets = provider.CreateProtector("Frakeeper.AlbumGuest.v1").ToTimeLimitedDataProtector();
    private const string Cookie = "Frakeeper.Guest";

    public string Hash(string password) => hasher.HashPassword(this, password);
    public bool Accepts(string hash, string password) =>
        hasher.VerifyHashedPassword(this, hash, password) != PasswordVerificationResult.Failed;

    public bool Unlocked(HttpContext context, Guid shareId)
    {
        if (!context.Request.Cookies.TryGetValue(Cookie, out var ticket)) return false;
        try { return tickets.Unprotect(ticket) == shareId.ToString("D"); }
        catch (CryptographicException) { return false; }
    }

    public void Grant(HttpContext context, Guid shareId)
    {
        var lifetime = TimeSpan.FromHours(8);
        context.Response.Cookies.Append(Cookie, tickets.Protect(shareId.ToString("D"), lifetime),
            new CookieOptions
            {
                HttpOnly = true, Secure = context.Request.IsHttps || origin.GuestHost(context.Request),
                SameSite = SameSiteMode.Strict, MaxAge = lifetime, Path = $"/api/shared/{shareId:D}"
            });
    }
}

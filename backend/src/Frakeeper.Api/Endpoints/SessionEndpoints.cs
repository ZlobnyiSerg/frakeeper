using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Frakeeper.Api.Security;
using Frakeeper.Application;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Frakeeper.Api.Endpoints;

internal static class SessionEndpoints
{
    public static void MapSession(this WebApplication app)
    {
        var group = app.MapGroup("/api/session").WithTags("Session");
        group.MapGet("", Current).WithName("GetSession").WithSummary("Read session status")
            .WithDescription("Issues an antiforgery token for the current identity. No credentials are returned.");
        group.MapPost("", Login).WithName("StartSession").WithSummary("Sign in as the owner")
            .WithDescription("Send the anonymous token in X-CSRF-Token. Replace it with the returned token on success.")
            .RequireRateLimiting("login").ProducesProblem(401).ProducesProblem(429).ProducesValidationProblem();
        group.MapDelete("", Logout).RequireAuthorization().WithName("EndSession").WithSummary("Sign out")
            .WithDescription("Clear the owner cookie. Refresh the session to obtain an anonymous token.");
    }

    private static Ok<SessionResponse> Current(HttpContext context, IAntiforgery forgery, IOwner owner, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return TypedResults.Ok(new SessionResponse(context.User.Identity?.IsAuthenticated == true,
            forgery.GetAndStoreTokens(context).RequestToken!, owner.Generated));
    }

    private static async Task<Ok<SessionResponse>> Login(LoginRequest request, HttpContext context, OwnerSessions sessions,
        IAntiforgery forgery, IOwner owner, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!owner.Accepts(request.Password)) throw new LibraryError("invalidPassword", 401);
        sessions.Revoke(context.User);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "owner"), new Claim(ClaimTypes.Sid, sessions.Create())],
            CookieAuthenticationDefaults.AuthenticationScheme));
        await context.SignInAsync(principal);
        context.User = principal;
        return Current(context, forgery, owner, ct);
    }

    private static async Task<NoContent> Logout(HttpContext context, OwnerSessions sessions, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        sessions.Revoke(context.User);
        await context.SignOutAsync();
        return TypedResults.NoContent();
    }
}

/// <summary>Local owner credentials for a session.</summary>
public sealed record LoginRequest
{
    [Required, MaxLength(512)]
    public required string Password { get; init; }
}

/// <summary>The current owner state and the token for subsequent mutations.</summary>
public sealed record SessionResponse(bool Authenticated, string CsrfToken, bool GeneratedPassword);

using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;

namespace Frakeeper.Api.Security;

/// <summary>One-process ownership makes logout effective immediately, including live progress streams.</summary>
public sealed class OwnerSessions(TimeProvider clock)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
    private sealed record Session(DateTimeOffset Expires)
    {
        public HashSet<HubCallerContext> Connections { get; } = [];
    }

    private readonly Dictionary<string, Session> sessions = [];
    private readonly Lock gate = new();

    internal string Create()
    {
        var key = Guid.NewGuid().ToString("N");
        lock (gate)
        {
            var now = clock.GetUtcNow();
            foreach (var id in sessions.Where(pair => pair.Value.Expires <= now).Select(pair => pair.Key).ToList())
                sessions.Remove(id);
            sessions.Add(key, new Session(now + Lifetime));
        }
        return key;
    }

    private static string Key(ClaimsPrincipal? user) => user?.FindFirstValue(ClaimTypes.Sid) ?? "";

    internal bool Accepts(ClaimsPrincipal? user)
    {
        lock (gate) return sessions.TryGetValue(Key(user), out var session) && session.Expires > clock.GetUtcNow();
    }

    internal bool Connect(HubCallerContext context)
    {
        lock (gate)
        {
            if (!sessions.TryGetValue(Key(context.User), out var session) || session.Expires <= clock.GetUtcNow()) return false;
            session.Connections.Add(context);
            return true;
        }
    }

    internal void Disconnect(HubCallerContext context)
    {
        lock (gate) sessions.GetValueOrDefault(Key(context.User))?.Connections.Remove(context);
    }

    internal void Revoke(ClaimsPrincipal user)
    {
        Session? session;
        lock (gate) sessions.Remove(Key(user), out session);
        if (session != null) foreach (var connection in session.Connections) connection.Abort();
    }
}

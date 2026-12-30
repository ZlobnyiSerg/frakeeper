using Frakeeper.Application.Import;
using Frakeeper.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Frakeeper.Api.Hubs;

[Authorize]
public sealed class ProgressHub(OwnerSessions sessions) : Hub
{
    public override Task OnConnectedAsync()
    {
        if (!sessions.Connect(Context)) Context.Abort();
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        sessions.Disconnect(Context);
        return base.OnDisconnectedAsync(exception);
    }
}

internal sealed class ProgressPublisher(IHubContext<ProgressHub> hub) : IProgressPublisher
{
    public Task PublishAsync(long batchId, long version, CancellationToken ct) =>
        hub.Clients.All.SendAsync("progress", new { batchId, version }, ct);
}

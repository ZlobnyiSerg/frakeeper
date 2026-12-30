using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Frakeeper.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Frakeeper.IntegrationTests;

internal static class TestApi
{
    internal static async Task<JsonElement> Get(this HttpClient client, string path) =>
        await client.GetFromJsonAsync<JsonElement>("/api/" + path);

    internal static async Task<JsonElement> Post(this HttpClient client, string path, object payload)
    {
        using var response = await client.PostAsJsonAsync("/api/" + path, payload);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    internal static async Task<JsonElement> Put(this HttpClient client, string path, object payload)
    {
        using var response = await client.PutAsJsonAsync("/api/" + path, payload);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    internal static async Task<Guid> Preview(this HttpClient client, string sourceId = "ftp", string mode = "Copy", string path = "")
    {
        var preview = await client.Post("imports/preview", new { sourceId, path, mode });
        return preview.GetProperty("token").GetGuid();
    }

    internal static async Task<long> Submit(this HttpClient client, Guid token, Guid? requestId = null)
    {
        using var response = await client.PostAsJsonAsync("/api/imports", new { token, requestId = requestId ?? Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var batch = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = batch.GetProperty("id").GetInt64();
        Assert.Equal($"/api/imports/{id}", response.Headers.Location?.OriginalString);
        return id;
    }

    internal static async Task<JsonElement> Import(this HttpClient client, string sourceId = "ftp", string mode = "Copy",
        bool success = true, string path = "")
    {
        var id = await client.Submit(await client.Preview(sourceId, mode, path));
        return await client.Complete(id, success);
    }

    internal static async Task<JsonElement> Complete(this HttpClient client, long id, bool success = true)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (true)
        {
            var response = await client.Get("imports/" + id);
            var state = response.GetProperty("state").GetString();
            if (state is "Completed" or "Failed")
            {
                var issues = string.Join(", ", response.GetProperty("issues").EnumerateArray().Select(i => i.GetProperty("code").GetString()));
                Assert.True((success ? "Completed" : "Failed") == state, $"Unexpected batch status {state} ({issues})");
                Assert.Equal(response.GetProperty("total").GetInt32(), response.GetProperty("done").GetInt32());
                return response;
            }
            await Task.Delay(60, timeout.Token);
        }
    }

    internal static PhotoDbContext OpenDatabase(this WebApplicationFactory<Program> host) =>
        host.Services.GetRequiredService<IDbContextFactory<PhotoDbContext>>().CreateDbContext();
}

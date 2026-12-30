using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Frakeeper.Infrastructure.Storage;

namespace Frakeeper.IntegrationTests;

public sealed class SessionTests
{
    [Fact]
    public async Task Owner_signs_in_with_csrf_and_can_sign_out()
    {
        await using var host = new LibraryHost();
        using var anon = host.CreateClient();
        var url = "/api/session";
        Assert.Equal(HttpStatusCode.Forbidden, (await anon.PostAsJsonAsync(url, new { password = LibraryHost.Password })).StatusCode);
        var state = await anon.GetFromJsonAsync<JsonElement>(url);
        Assert.False(state.GetProperty("authenticated").GetBoolean());
        Assert.False(state.GetProperty("generatedPassword").GetBoolean());
        Assert.True(Directory.Exists(Path.Combine(host.Home, "state")));
        anon.DefaultRequestHeaders.Add("X-CSRF-Token", state.GetProperty("csrfToken").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync(url, new { password = "wrong" })).StatusCode);
        using var owner = await host.SignIn();
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.DeleteAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_a_previously_issued_cookie_and_progress_is_same_origin()
    {
        await using var host = new LibraryHost();
        using var owner = host.CreateClient();
        var state = await owner.Get("session");
        owner.DefaultRequestHeaders.Add("X-CSRF-Token", state.GetProperty("csrfToken").GetString());
        using var login = await owner.PostAsJsonAsync("/api/session", new { password = LibraryHost.Password });
        login.EnsureSuccessStatusCode();
        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("Frakeeper.Owner=")).Split(';')[0];
        owner.DefaultRequestHeaders.Remove("X-CSRF-Token");
        var authenticated = await login.Content.ReadFromJsonAsync<JsonElement>();
        owner.DefaultRequestHeaders.Add("X-CSRF-Token", authenticated.GetProperty("csrfToken").GetString());
        using var request = new HttpRequestMessage(HttpMethod.Post, "/hubs/progress/negotiate?negotiateVersion=1");
        request.Headers.Add("Origin", "http://localhost:9001");
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.SendAsync(request)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync("/api/session")).StatusCode);
        using var old = host.CreateClient();
        old.DefaultRequestHeaders.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await old.GetAsync("/api/captures")).StatusCode);
    }

    [Fact]
    public async Task Local_host_only_and_openapi_metadata()
    {
        await using var host = new LibraryHost();
        using var client = host.CreateClient();
        var openapi = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        Assert.True(openapi.GetProperty("paths").TryGetProperty("/api/session", out _));
        client.DefaultRequestHeaders.Host = "other.example";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task Overlapping_roots_are_refused_before_any_archive_writes()
    {
        await using var host = new LibraryHost();
        Assert.Throws<InvalidOperationException>(() => new StorageLayout(new LibraryOptions
        {
            Home = host.Home,
            Sources = [new SourceOptions { Id = "bad", Path = Path.Combine(host.Archive, "sub") }]
        }));
        Assert.False(Directory.Exists(host.Archive));
    }
}

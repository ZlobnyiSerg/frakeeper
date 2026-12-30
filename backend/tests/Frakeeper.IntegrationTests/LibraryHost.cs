using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Frakeeper.IntegrationTests;

public sealed class LibraryHost : WebApplicationFactory<Program>
{
    public const string Password = "test-only-isolated-owner";
    public string Home { get; } = Path.Combine(Path.GetTempPath(), "FrakeeperTests", Guid.NewGuid().ToString("N"));
    public string Inbox => Path.Combine(Home, "incoming");
    public string Card => Path.Combine(Home, "card");
    public string Archive => Path.Combine(Home, "library");
    public string Backup => Path.Combine(Home, "replica");
    public bool ReplicaEnabled { get; set; }
    public bool MoveEnabled { get; set; }
    public Dictionary<string, string> Overrides { get; } = new();

    public LibraryHost()
    {
        Directory.CreateDirectory(Inbox);
        Directory.CreateDirectory(Card);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Frakeeper:Home", Home);
        builder.UseSetting("Frakeeper:Password", Password);
        builder.UseSetting("Frakeeper:Sources:0:Id", "ftp");
        builder.UseSetting("Frakeeper:Sources:0:Path", Inbox);
        builder.UseSetting("Frakeeper:Sources:0:AllowMove", MoveEnabled.ToString());
        builder.UseSetting("Frakeeper:Sources:1:Id", "card");
        builder.UseSetting("Frakeeper:Sources:1:Path", Card);
        builder.UseSetting("Frakeeper:StableSeconds", "1");
        builder.UseSetting("Frakeeper:RescanSeconds", "3");
        if (ReplicaEnabled) builder.UseSetting("Frakeeper:Backup", Backup);
        foreach (var (key, value) in Overrides) builder.UseSetting("Frakeeper:" + key, value);
    }

    public Task<HttpClient> SignIn() => SignInOn(this);

    public async Task<HttpClient> SignInOn(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        var session = await client.GetFromJsonAsync<JsonElement>("/api/session");
        client.DefaultRequestHeaders.Add("X-CSRF-Token", session.GetProperty("csrfToken").GetString());
        using var login = await client.PostAsJsonAsync("/api/session", new { password = Password });
        login.EnsureSuccessStatusCode();
        var signedIn = await login.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(signedIn.GetProperty("authenticated").GetBoolean());
        client.DefaultRequestHeaders.Remove("X-CSRF-Token");
        client.DefaultRequestHeaders.Add("X-CSRF-Token", signedIn.GetProperty("csrfToken").GetString());
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(Home)) Directory.Delete(Home, recursive: true);
    }
}

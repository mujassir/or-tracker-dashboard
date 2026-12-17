using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace OrTracker.Tests;

/// <summary>The hardcoded admin sign-in, and that the API is closed without it. HIS is not configured here.</summary>
public sealed class AuthTests : IClassFixture<AuthTests.App>
{
    public sealed class App : WebApplicationFactory<Program>
    {
        private readonly string _data = Path.Combine(Path.GetTempPath(), "ortracker-tests-" + Guid.NewGuid().ToString("N"));
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("DataFolder", _data).UseSetting("LogFolder", Path.Combine(_data, "logs"))
            .UseSetting("Vida:ServerUrl", ""); // VIDA sign-in off: only the settings login (VidaAuthTests covers VIDA)
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { Directory.Delete(_data, true); } catch (IOException) { }
        }
    }

    private readonly App _app;
    public AuthTests(App app) => _app = app;

    private HttpClient Client() => _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

    [Fact]
    public async Task Admin_with_password_123_signs_in_and_gets_a_cookie()
    {
        var c = Client();
        var res = await c.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = "123" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains(res.Headers.GetValues("Set-Cookie"), v => v.StartsWith("ortracker.auth="));
        var me = await c.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("admin", me.GetProperty("userName").GetString());
    }

    [Theory]
    [InlineData("admin", "wrong")]
    [InlineData("admin", "")]
    [InlineData("someone", "123")]
    public async Task Wrong_credentials_are_refused(string user, string password)
    {
        var res = await Client().PostAsJsonAsync("/api/auth/login", new { userName = user, password });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("UNAUTHORIZED", body.GetProperty("error").GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("/api/doctors")]
    [InlineData("/api/health")]
    [InlineData("/api/auth/me")]
    public async Task The_api_needs_a_sign_in(string path)
    {
        var res = await Client().GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Sign_out_ends_the_session()
    {
        var c = Client();
        await c.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = "123" });
        await c.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Without_HIS_settings_the_doctor_list_says_so()
    {
        var c = Client();
        await c.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = "123" });
        var res = await c.GetAsync("/api/doctors");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("HIS_UNAVAILABLE", body.GetProperty("error").GetProperty("code").GetString());
    }
}

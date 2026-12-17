using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OrTracker.Api.Auth;

namespace OrTracker.Tests;

/// <summary>
/// HIS users sign in at VIDA from the browser and send VIDA's token to the API, which checks it (here: by VIDA's signing key). The
/// backup login from settings keeps its cookie. HIS is not configured.
/// </summary>
public sealed class VidaAuthTests : IClassFixture<VidaAuthTests.App>
{
    public const string Key = "test-signing-key-of-vida-0123456789-abcdefghij";

    /// <summary>A stand-in for VIDA's token check endpoint (ValidateUrl).</summary>
    public sealed class FakeVida : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);
        public int Calls { get; private set; }
        public Uri? LastUrl { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastUrl = request.RequestUri;
            return Task.FromResult(Answer(request));
        }
    }

    /// <summary>The app with VIDA set up; Token settings from the subclass (by default VIDA's signing key).</summary>
    public class App : WebApplicationFactory<Program>
    {
        public FakeVida Vida { get; } = new();
        private readonly string _data = Path.Combine(Path.GetTempPath(), "ortracker-tests-" + Guid.NewGuid().ToString("N"));

        protected virtual IWebHostBuilder Token(IWebHostBuilder b) => b.UseSetting("Vida:Token:SigningKey", Key);

        protected override void ConfigureWebHost(IWebHostBuilder builder) => Token(builder
            .UseSetting("DataFolder", _data).UseSetting("LogFolder", Path.Combine(_data, "logs"))
            .UseSetting("Vida:ServerUrl", "https://vida.test/api")
            .UseSetting("Vida:Token:AcceptUnsignedTokens", "false")
            .UseSetting("Vida:EnforceRoles", "false") // no HIS here: RoleTests covers roles
            .UseSetting("His:SetupId", "010266").UseSetting("His:ProjectId", "15")
            .UseSetting("Vida:AdminRoles:0", "OR Admin")
            .ConfigureTestServices(s => s.AddHttpClient<VidaLogin>().ConfigurePrimaryHttpMessageHandler(() => Vida)));

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { Directory.Delete(_data, true); } catch (IOException) { }
        }
    }

    /// <summary>No signing key, no ValidateUrl: tokens accepted by expiry alone (what the HIS env runs with until VIDA has a check).</summary>
    public sealed class ExpiryOnlyApp : App
    {
        protected override IWebHostBuilder Token(IWebHostBuilder b) => b.UseSetting("Vida:Token:AcceptUnsignedTokens", "true");
    }

    /// <summary>Nothing set: every token refused.</summary>
    public sealed class OffApp : App
    {
        protected override IWebHostBuilder Token(IWebHostBuilder b) => b;
    }

    /// <summary>Tokens checked by asking VIDA.</summary>
    public sealed class AskVidaApp : App
    {
        protected override IWebHostBuilder Token(IWebHostBuilder b) => b.UseSetting("Vida:Token:ValidateUrl", "accounts/validate");
    }

    private readonly App _app;
    public VidaAuthTests(App app) => _app = app;

    /// <summary>A token like VIDA's: its claims, for this hospital, issued now, a week long, signed with key (or Key).</summary>
    public static string Token(string? key = Key, string id = "2804", string group = "010266", string facility = "15",
        DateTime? issued = null, DateTime? expires = null, string doctorId = "0")
    {
        var at = issued ?? DateTime.UtcNow;
        var d = new SecurityTokenDescriptor
        {
            Claims = new Dictionary<string, object>
            {
                ["sub"] = id, ["id"] = id, ["email"] = "test.user@example.test", ["Name"] = "TEST USER", ["EmployeeId"] = "1485",
                ["FacilityGroupId"] = group, ["FacilityId"] = facility, ["DoctorId"] = doctorId, ["SESSIONID"] = "s-123",
            },
            IssuedAt = at, NotBefore = at, Expires = expires ?? at.AddDays(7),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key ?? Key)), SecurityAlgorithms.HmacSha256),
        };
        return new JsonWebTokenHandler().CreateToken(d);
    }

    public static HttpClient WithToken(WebApplicationFactory<Program> app, string token)
    {
        var c = app.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    [Fact]
    public async Task The_config_gives_the_browser_VIDAs_login_and_no_secret()
    {
        var c = _app.CreateClient();
        var v = (await c.GetFromJsonAsync<JsonElement>("/api/auth/config")).GetProperty("vida");
        Assert.True(v.GetProperty("enabled").GetBoolean());
        Assert.Equal("https://vida.test/api/accounts/authenticate", v.GetProperty("loginUrl").GetString());
        Assert.Equal("userId", v.GetProperty("userNameField").GetString());
        Assert.True(v.GetProperty("userNameAsNumber").GetBoolean());
        Assert.Equal("facilityGroupId", v.GetProperty("setupIdField").GetString());
        Assert.Equal("010266", v.GetProperty("setupId").GetString());
        Assert.Equal("facilityId", v.GetProperty("projectIdField").GetString());
        Assert.Equal(15, v.GetProperty("projectId").GetInt32());
        Assert.Equal("access_token", v.GetProperty("tokenField").GetString());
        Assert.Equal("signature", v.GetProperty("tokenCheck").GetString());
        Assert.DoesNotContain(Key, v.GetRawText());
    }

    [Fact]
    public async Task A_VIDA_token_signs_the_user_in_as_admin_on_every_request()
    {
        var c = WithToken(_app, Token());
        var res = await c.PostAsync("/api/auth/session", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var me = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("2804", me.GetProperty("userName").GetString());
        Assert.Equal("TEST USER", me.GetProperty("displayName").GetString());
        Assert.Equal("admin", me.GetProperty("role").GetString());
        Assert.Equal("vida", me.GetProperty("source").GetString());

        // No cookie: the token alone, on each request.
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/auth/me")).StatusCode);
        var status = await c.GetFromJsonAsync<JsonElement>("/api/auth/status");
        Assert.Equal("2804", status.GetProperty("user").GetProperty("userName").GetString());
    }

    [Fact]
    public async Task The_profile_shows_the_token_claims_but_never_the_token()
    {
        var token = Token();
        var c = WithToken(_app, token);
        var res = await c.GetAsync("/api/auth/profile");
        var text = await res.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var p = JsonDocument.Parse(text).RootElement;
        Assert.Equal(2804, p.GetProperty("memberId").GetInt32());
        Assert.Equal("signature", p.GetProperty("tokenCheck").GetString());
        Assert.False(string.IsNullOrEmpty(p.GetProperty("tokenExpires").GetString()));
        var claims = p.GetProperty("vida").EnumerateArray().ToDictionary(f => f.GetProperty("name").GetString()!, f => f.GetProperty("value").GetString());
        Assert.Equal("test.user@example.test", claims["jwt.email"]);
        Assert.Equal("010266", claims["jwt.FacilityGroupId"]);
        Assert.DoesNotContain("jwt.SESSIONID", claims.Keys); // a session id is a secret
        Assert.DoesNotContain(token, text);
        Assert.DoesNotContain(token.Split('.')[2], text);
        Assert.DoesNotContain(Key, text);
    }

    public static TheoryData<string, string, string> Refused() => new()
    {
        { "wrong key", Token(key: "another-key-that-is-long-enough-0123456789-xyz"), "signature" },
        { "expired", Token(issued: DateTime.UtcNow.AddDays(-8), expires: DateTime.UtcNow.AddDays(-1)), "expired" },
        { "other hospital", Token(group: "010999"), "not this hospital" },
        { "other project", Token(facility: "16"), "not this hospital" },
        { "too old a session", Token(issued: DateTime.UtcNow.AddHours(-9)), "more than 8 hours" },
        { "not a JWT", "abc.def", "not a JWT" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task A_bad_token_is_refused_with_its_reason(string why, string token, string reason)
    {
        _ = why;
        var c = WithToken(_app, token);
        var res = await c.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains(reason, res.Headers.GetValues("X-Auth-Error").Single());
        var status = await c.GetFromJsonAsync<JsonElement>("/api/auth/status");
        Assert.Equal(JsonValueKind.Null, status.GetProperty("user").ValueKind);
        Assert.Contains(reason, status.GetProperty("tokenError").GetString());
        var session = await c.PostAsync("/api/auth/session", null);
        Assert.Equal(HttpStatusCode.Unauthorized, session.StatusCode);
        Assert.Contains(reason, session.Headers.GetValues("X-Auth-Error").Single());
    }

    [Fact]
    public async Task The_backup_login_from_settings_keeps_its_cookie()
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var res = await c.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = "123" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var p = await c.GetFromJsonAsync<JsonElement>("/api/auth/profile");
        Assert.Equal("settings", p.GetProperty("source").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task What_the_browser_saw_at_VIDA_is_in_the_recent_sign_ins()
    {
        var anon = _app.CreateClient();
        var res = await anon.PostAsJsonAsync("/api/auth/attempt", new
        {
            userName = "2805", outcome = "otp-wrong",
            trace = new { step = "OTP check", url = "https://vida.test/api/Authentication/VerifyOtp", sent = new[] { "otp=(6 characters)" }, status = 200, message = "Invalid OTP" },
        });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        await anon.PostAsJsonAsync("/api/auth/attempt", new { userName = "2805", outcome = "something made up" });

        var p = await WithToken(_app, Token()).GetFromJsonAsync<JsonElement>("/api/auth/profile");
        var recent = p.GetProperty("recentSignIns").EnumerateArray().ToList();
        var wrong = recent.First(a => a.GetProperty("outcome").GetString() == "otp-wrong");
        Assert.Equal("browser", wrong.GetProperty("via").GetString());
        Assert.Equal("Invalid OTP", wrong.GetProperty("trace").GetProperty("message").GetString());
        Assert.Contains(recent, a => a.GetProperty("outcome").GetString() == "other");
    }

    [Theory]
    [InlineData("accessToken", true)]
    [InlineData("data.refresh_token", true)]
    [InlineData("PIN", true)]
    [InlineData("SaltHash", true)]
    [InlineData("FingerImage", true)]
    [InlineData("apiKey", true)]
    [InlineData("data.otp", true)]
    [InlineData("otpCode", true)]
    [InlineData("isOtpRequired", false)]
    [InlineData("MemberName", false)]
    [InlineData("Email", false)]
    [InlineData("ConsultantID", false)]
    [InlineData("OrganizationalRole", false)]
    public void Secrets_are_recognised_by_name(string name, bool secret) => Assert.Equal(secret, VidaLogin.IsSecret(name));
}

/// <summary>Until VIDA has a token check: tokens accepted by their expiry (and hospital), whoever signed them.</summary>
public sealed class VidaExpiryOnlyTests(VidaAuthTests.ExpiryOnlyApp app) : IClassFixture<VidaAuthTests.ExpiryOnlyApp>
{
    [Fact]
    public async Task Any_unexpired_token_for_this_hospital_is_accepted()
    {
        var c = VidaAuthTests.WithToken(app, VidaAuthTests.Token(key: "whatever-key-vida-uses-we-do-not-know-it-012345"));
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync("/api/auth/session", null)).StatusCode);
        Assert.Equal("expiry only", (await c.GetFromJsonAsync<JsonElement>("/api/auth/config")).GetProperty("vida").GetProperty("tokenCheck").GetString());
    }

    [Fact]
    public async Task An_expired_token_or_another_hospital_is_still_refused()
    {
        var expired = VidaAuthTests.WithToken(app, VidaAuthTests.Token(issued: DateTime.UtcNow.AddDays(-8), expires: DateTime.UtcNow.AddDays(-1)));
        var res = await expired.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("expired", res.Headers.GetValues("X-Auth-Error").Single());
        Assert.Equal(HttpStatusCode.Unauthorized, (await VidaAuthTests.WithToken(app, VidaAuthTests.Token(group: "010999")).GetAsync("/api/auth/me")).StatusCode);
    }
}

public sealed class VidaTokensOffTests(VidaAuthTests.OffApp app) : IClassFixture<VidaAuthTests.OffApp>
{
    [Fact]
    public async Task With_no_way_to_check_tokens_every_token_is_refused()
    {
        var res = await VidaAuthTests.WithToken(app, VidaAuthTests.Token()).GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("cannot check VIDA tokens", res.Headers.GetValues("X-Auth-Error").Single());
    }
}

public sealed class VidaAskTests(VidaAuthTests.AskVidaApp app) : IClassFixture<VidaAuthTests.AskVidaApp>
{
    [Fact]
    public async Task VIDA_is_asked_once_per_token_and_its_no_is_a_refusal()
    {
        app.Vida.Answer = r => new HttpResponseMessage(r.Headers.Authorization?.Scheme == "Bearer" ? HttpStatusCode.OK : HttpStatusCode.BadRequest);
        var good = VidaAuthTests.Token(key: "unknown-to-us-but-vida-knows-it-0123456789-abc");
        var c = VidaAuthTests.WithToken(app, good);
        var before = app.Vida.Calls;
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(before + 1, app.Vida.Calls); // the answer is reused
        Assert.Equal("https://vida.test/api/accounts/validate", app.Vida.LastUrl!.ToString());

        app.Vida.Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var res = await VidaAuthTests.WithToken(app, VidaAuthTests.Token(id: "2805")).GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("VIDA did not accept", res.Headers.GetValues("X-Auth-Error").Single());

        app.Vida.Answer = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);
        res = await VidaAuthTests.WithToken(app, VidaAuthTests.Token(id: "2806")).GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("could not check", res.Headers.GetValues("X-Auth-Error").Single());
    }
}

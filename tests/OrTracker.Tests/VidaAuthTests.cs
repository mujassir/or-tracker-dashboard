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
/// HIS users sign in through the API, which calls VIDA and gives back VIDA's token; the API checks it on every request (here: by VIDA's signing key). The
/// backup login from settings keeps its cookie. HIS is not configured.
/// </summary>
public sealed class VidaAuthTests : IClassFixture<VidaAuthTests.App>
{
    public const string Key = "test-signing-key-of-vida-0123456789-abcdefghij";

    /// <summary>A stand-in for VIDA: its login, code and token check endpoints.</summary>
    public sealed class FakeVida : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);
        public int Calls { get; private set; }
        public Uri? LastUrl { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastUrl = request.RequestUri;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return Answer(request);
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
    public async Task The_config_says_VIDA_is_on_and_no_more()
    {
        var v = (await _app.CreateClient().GetFromJsonAsync<JsonElement>("/api/auth/config")).GetProperty("vida");
        Assert.True(v.GetProperty("enabled").GetBoolean());
        Assert.Equal("signature", v.GetProperty("tokenCheck").GetString());
        Assert.DoesNotContain("vida.test", v.GetRawText());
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

/// <summary>The sign-in calls this server makes to VIDA for the browser.</summary>
public sealed class VidaServerLoginTests : IDisposable
{
    private readonly VidaAuthTests.App _app = new(); // its own app per test: VIDA's answers and the per-address limit are not shared
    public void Dispose() => _app.Dispose();

    private static HttpResponseMessage Json(object o, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = JsonContent.Create(o) };
    private static async Task<JsonElement> Read(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private static async Task<(string? Code, string? Message)> Error(HttpResponseMessage r)
    {
        var e = (await Read(r)).GetProperty("error");
        return (e.GetProperty("code").GetString(), e.GetProperty("message").GetString());
    }
    private Task<HttpResponseMessage> Login(string user = "2804", string password = "s3cret-pw") =>
        _app.CreateClient().PostAsJsonAsync("/api/auth/vida/login", new { userName = user, password });

    [Fact]
    public async Task The_server_signs_in_at_VIDA_and_the_token_then_works()
    {
        var token = VidaAuthTests.Token();
        _app.Vida.Answer = _ => Json(new { success = true, access_token = token });
        var res = await Login();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(token, (await Read(res)).GetProperty("token").GetString());
        Assert.Equal("https://vida.test/api/accounts/authenticate", _app.Vida.LastUrl!.ToString());
        var sent = JsonDocument.Parse(_app.Vida.LastBody!).RootElement;
        Assert.Equal(2804, sent.GetProperty("userId").GetInt32()); // a number
        Assert.Equal("s3cret-pw", sent.GetProperty("password").GetString());
        Assert.Equal("010266", sent.GetProperty("facilityGroupId").GetString());
        Assert.Equal(15, sent.GetProperty("facilityId").GetInt32());

        var c = VidaAuthTests.WithToken(_app, token);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync("/api/auth/session", null)).StatusCode);
        var profile = await c.GetStringAsync("/api/auth/profile");
        Assert.Contains("signed-in-at-vida", profile);
        Assert.DoesNotContain("s3cret-pw", profile);
        Assert.DoesNotContain(token, profile);
    }

    [Fact]
    public async Task A_wrong_password_is_401_with_VIDAs_message()
    {
        _app.Vida.Answer = _ => Json(new { success = false, message = "Invalid user ID or password" });
        var res = await Login();
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal(("REFUSED", "Invalid user ID or password"), await Error(res));
    }

    [Fact]
    public async Task VIDA_down_or_failing_is_503_not_a_wrong_password()
    {
        _app.Vida.Answer = _ => throw new HttpRequestException("no", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused));
        var res = await Login();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        var (code, message) = await Error(res);
        Assert.Equal("VIDA_UNAVAILABLE", code);
        Assert.Contains("Connection refused", message);

        _app.Vida.Answer = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Login()).StatusCode);
    }

    [Fact]
    public async Task An_answer_without_a_token_does_not_sign_in()
    {
        _app.Vida.Answer = _ => Json(new { success = true });
        var res = await Login();
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("without a token", (await Error(res)).Message);
    }

    [Fact]
    public async Task The_code_step_sends_back_only_the_carried_fields()
    {
        _app.Vida.Answer = _ => Json(new { success = false, isOtpRequired = true, message = "OTP sent", otpToken = "ref-1" });
        var step = await Read(await Login());
        Assert.True(step.GetProperty("otpRequired").GetBoolean());
        Assert.Equal("ref-1", step.GetProperty("carry").GetProperty("otpToken").GetString());

        var token = VidaAuthTests.Token();
        _app.Vida.Answer = _ => Json(new { success = true, access_token = token });
        Task<HttpResponseMessage> Verify() => _app.CreateClient().PostAsJsonAsync("/api/auth/vida/otp",
            new { userName = "2804", password = "s3cret-pw", code = "123456", carry = new { otpToken = "ref-1", userId = "1", facilityId = "99" } });
        Assert.Equal(token, (await Read(await Verify())).GetProperty("token").GetString());
        Assert.Equal("https://vida.test/api/Authentication/VerifyOtp", _app.Vida.LastUrl!.ToString());
        var sent = JsonDocument.Parse(_app.Vida.LastBody!).RootElement;
        Assert.Equal("123456", sent.GetProperty("otp").GetString());
        Assert.Equal("ref-1", sent.GetProperty("otpToken").GetString());
        Assert.Equal(2804, sent.GetProperty("userId").GetInt32()); // not the browser's
        Assert.Equal(15, sent.GetProperty("facilityId").GetInt32());
        Assert.False(sent.TryGetProperty("password", out _)); // only in "resubmit" mode

        _app.Vida.Answer = _ => Json(new { success = false, message = "Invalid OTP" });
        Assert.Equal(("OTP_INVALID", "Invalid OTP"), await Error(await Verify()));
    }

    [Fact]
    public async Task Too_many_tries_from_one_address_are_stopped_before_VIDA()
    {
        _app.Vida.Answer = _ => Json(new { success = false });
        for (var i = 0; i < 30; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await Login()).StatusCode);
        Assert.Equal(429, (int)(await Login()).StatusCode);
        Assert.Equal(30, _app.Vida.Calls);
    }

    [Fact]
    public async Task The_VIDA_check_is_for_admins_and_sends_no_user()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().PostAsync("/api/auth/vida/check", null)).StatusCode);
        _app.Vida.Answer = _ => Json(new { message = "userId is required" }, HttpStatusCode.BadRequest);
        var res = await VidaAuthTests.WithToken(_app, VidaAuthTests.Token()).PostAsync("/api/auth/vida/check", null);
        Assert.Equal(400, (await Read(res)).GetProperty("status").GetInt32());
        Assert.Equal("{}", _app.Vida.LastBody);
    }
}

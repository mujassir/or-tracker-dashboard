using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OrTracker.Api.Auth;

namespace OrTracker.Tests;

/// <summary>Sign-in of HIS users through VIDA (a fake VIDA here), beside the backup login from settings. HIS is not configured.</summary>
public sealed class VidaAuthTests : IClassFixture<VidaAuthTests.App>
{
    /// <summary>A stand-in for the VIDA API: answers with whatever the test sets, and keeps the last request.</summary>
    public sealed class FakeVida : HttpMessageHandler
    {
        public Func<HttpResponseMessage> Answer { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK);
        /// <summary>When set, answers by path and body instead of Answer (for the two steps of a one-time code sign-in).</summary>
        public Func<string, JsonElement, HttpResponseMessage>? Route { get; set; }
        public Uri? LastUrl { get; private set; }
        public JsonElement? LastBody { get; private set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastUrl = request.RequestUri;
            LastBody = request.Content is null ? null : JsonDocument.Parse(await request.Content.ReadAsStringAsync(ct)).RootElement.Clone();
            return Route is { } r ? r(request.RequestUri!.AbsolutePath, LastBody ?? default) : Answer();
        }

        public static Func<HttpResponseMessage> Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
            () => new HttpResponseMessage(status) { Content = JsonContent.Create(body) };
    }

    public sealed class App : WebApplicationFactory<Program>
    {
        public FakeVida Vida { get; } = new();
        private readonly string _data = Path.Combine(Path.GetTempPath(), "ortracker-tests-" + Guid.NewGuid().ToString("N"));

        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
            .UseSetting("DataFolder", _data).UseSetting("LogFolder", Path.Combine(_data, "logs"))
            .UseSetting("Vida:ServerUrl", "https://vida.test/api")
            .UseSetting("His:SetupId", "010266").UseSetting("His:ProjectId", "15")
            .UseSetting("Vida:AdminRoles:0", "OR Admin")
            .UseSetting("Vida:DoctorRoles:0", "42")
            .ConfigureTestServices(s => s.AddHttpClient<VidaLogin>().ConfigurePrimaryHttpMessageHandler(() => Vida));

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { Directory.Delete(_data, true); } catch (IOException) { }
        }
    }

    private readonly App _app;
    public VidaAuthTests(App app) => _app = app;

    private HttpClient Client() => _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

    [Fact]
    public async Task A_HIS_user_VIDA_accepts_signs_in_as_admin()
    {
        _app.Vida.Route = null;
        _app.Vida.Answer = FakeVida.Json(new { isSuccess = true, data = new { memberId = 2804, memberName = "Dr. Sara Malik", accessToken = "abc.def.ghi" } });
        var c = Client();
        var res = await c.PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "his-pass" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var me = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Dr. Sara Malik", me.GetProperty("displayName").GetString());
        Assert.Equal("admin", me.GetProperty("role").GetString());
        Assert.Equal("vida", me.GetProperty("source").GetString());
        // The request VIDA got: the configured path and field names.
        Assert.Equal("https://vida.test/api/accounts/authenticate", _app.Vida.LastUrl!.ToString());
        Assert.Equal(2804, _app.Vida.LastBody!.Value.GetProperty("userId").GetInt64()); // a number, as VIDA wants
        Assert.Equal("his-pass", _app.Vida.LastBody!.Value.GetProperty("password").GetString());
        // The hospital, from the His section: setupId a string (it can start with 0), projectId a number.
        Assert.Equal("010266", _app.Vida.LastBody!.Value.GetProperty("facilityGroupId").GetString());
        Assert.Equal(15, _app.Vida.LastBody!.Value.GetProperty("facilityId").GetInt32());
    }

    [Fact]
    public async Task The_profile_shows_the_VIDA_answer_without_tokens_and_matches_roles()
    {
        _app.Vida.Route = null;
        _app.Vida.Answer = FakeVida.Json(new { isSuccess = true, data = new { memberId = 2804, memberName = "Dr. Sara Malik", email = "s@x.test", token = "secret-jwt", roles = new[] { "OR Admin", "42" } } });
        var c = Client();
        await c.PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "his-pass" });
        var p = await c.GetFromJsonAsync<JsonElement>("/api/auth/profile");

        Assert.Equal(2804, p.GetProperty("memberId").GetInt32());
        var vida = p.GetProperty("vida").EnumerateArray().Select(f => f.GetProperty("name").GetString()).ToList();
        Assert.Contains("data.email", vida);
        Assert.DoesNotContain("data.token", vida);
        Assert.DoesNotContain("secret-jwt", p.GetRawText());
        Assert.Equal("admin", p.GetProperty("access").GetProperty("wouldBe").GetString());
        Assert.False(p.GetProperty("access").GetProperty("enforced").GetBoolean());
        var matches = p.GetProperty("roles").EnumerateArray().SelectMany(r => r.GetProperty("matches").EnumerateArray().Select(m => m.GetString())).ToList();
        Assert.Contains("admin", matches);
        Assert.Contains("doctor", matches);
        // HIS is not set up here: the profile says so instead of failing.
        Assert.NotEmpty(p.GetProperty("errors").EnumerateArray());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"message":"Invalid user"}""")]
    [InlineData(HttpStatusCode.BadRequest, "")]
    [InlineData(HttpStatusCode.OK, """{"isSuccess":false,"message":"Invalid user name or password"}""")]
    [InlineData(HttpStatusCode.OK, """{"Data":{"IsAuthenticated":false}}""")]
    public async Task VIDA_refusing_is_a_wrong_password(HttpStatusCode status, string body)
    {
        _app.Vida.Route = null;
        _app.Vida.Answer = () => new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        var res = await Client().PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "wrong" });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task VIDA_down_says_so()
    {
        _app.Vida.Route = null;
        _app.Vida.Answer = () => throw new HttpRequestException("No such host is known.",
            new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound));
        var c = Client();
        var res = await c.PostAsJsonAsync("/api/auth/login", new { userName = "down-user", password = "his-pass" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("VIDA_UNAVAILABLE", body.GetProperty("error").GetProperty("code").GetString());

        // The backup admin sees why in the recent sign-ins: DNS.
        await c.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = "123" });
        var p = await c.GetFromJsonAsync<JsonElement>("/api/auth/profile");
        var attempt = p.GetProperty("recentSignIns").EnumerateArray().First(a => a.GetProperty("userName").GetString() == "down-user");
        Assert.Equal("vida-unreachable", attempt.GetProperty("outcome").GetString());
        Assert.StartsWith("DNS", attempt.GetProperty("trace").GetProperty("error").GetString());
        Assert.Contains(p.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("title").GetString() == "VIDA settings");
    }

    [Fact]
    public async Task The_backup_login_from_settings_does_not_ask_VIDA()
    {
        var before = _app.Vida.Calls;
        var c = Client();
        var res = await c.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = "123" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(before, _app.Vida.Calls);
        var p = await c.GetFromJsonAsync<JsonElement>("/api/auth/profile");
        Assert.Equal("settings", p.GetProperty("source").GetString());
    }

    /// <summary>VIDA asks for a one-time code: step 1 answers otpRequired, step 2 sends the code with the step-1 token to VerifyOtp.</summary>
    private void OtpVida(string goodCode = "123456") => _app.Vida.Route = (path, body) => path switch
    {
        "/api/accounts/authenticate" => FakeVida.Json(new { isSuccess = false, isOtpRequired = true, message = "OTP sent to 05******12", data = new { otpToken = new string('t', 500) } })(),
        "/api/Authentication/VerifyOtp" when body.GetProperty("otp").GetString() == goodCode && body.GetProperty("otpToken").GetString() == new string('t', 500)
            => FakeVida.Json(new { isSuccess = true, data = new { memberId = 2804, memberName = "Dr. Sara Malik" } })(),
        _ => FakeVida.Json(new { isSuccess = false, message = "Invalid OTP" })(),
    };

    [Fact]
    public async Task A_one_time_code_step_signs_in_with_the_right_code()
    {
        OtpVida();
        var c = Client();
        var step1 = await (await c.PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "his-pass" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(step1.GetProperty("otpRequired").GetBoolean());
        Assert.Equal("OTP sent to 05******12", step1.GetProperty("message").GetString());
        Assert.False(step1.TryGetProperty("otpToken", out _)); // the token stays on the server
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/auth/me")).StatusCode);

        var id = step1.GetProperty("challengeId").GetString();
        var wrong = await c.PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "his-pass", otp = "000000", challengeId = id });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("OTP_INVALID", (await wrong.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());

        var ok = await c.PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "his-pass", otp = "123456", challengeId = id });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("Dr. Sara Malik", (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayName").GetString());
        // The code is sent to VerifyOtp with the user name and the hospital, never the password.
        Assert.False(_app.Vida.LastBody!.Value.TryGetProperty("password", out _));
        Assert.Equal(2804, _app.Vida.LastBody!.Value.GetProperty("userId").GetInt64());
        Assert.Equal(15, _app.Vida.LastBody!.Value.GetProperty("facilityId").GetInt32());

        // Used: the same challenge cannot sign in again.
        var reuse = await Client().PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "his-pass", otp = "123456", challengeId = id });
        Assert.Equal("OTP_EXPIRED", (await reuse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());

        var p = await c.GetFromJsonAsync<JsonElement>("/api/auth/profile");
        Assert.Equal("OTP check", p.GetProperty("signInTrace").GetProperty("step").GetString());
        Assert.Contains("otp=(6 characters)", p.GetProperty("signInTrace").GetProperty("sent").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("tttttttttt", p.GetRawText());
    }

    [Fact]
    public async Task Another_users_challenge_or_too_many_codes_ends_the_sign_in()
    {
        OtpVida();
        var c = Client();
        var step1 = await (await c.PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "his-pass" })).Content.ReadFromJsonAsync<JsonElement>();
        var id = step1.GetProperty("challengeId").GetString();

        var other = await c.PostAsJsonAsync("/api/auth/login", new { userName = "9999", password = "x", otp = "123456", challengeId = id });
        Assert.Equal("OTP_EXPIRED", (await other.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());

        string? code = null;
        for (var i = 0; i < 5; i++)
            code = (await (await c.PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "his-pass", otp = "000000", challengeId = id }))
                .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString();
        Assert.Equal("OTP_EXPIRED", code);
        var late = await c.PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "his-pass", otp = "123456", challengeId = id });
        Assert.Equal(HttpStatusCode.Unauthorized, late.StatusCode);
    }

    /// <summary>A made-up token in VIDA's shape (claims as VIDA sends them; not a real user, not signed).</summary>
    private static string FakeJwt(object claims)
    {
        static string B64(object o) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(o)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{B64(new { alg = "HS256", typ = "JWT" })}.{B64(claims)}.c2lnbmF0dXJlLW5vdC1jaGVja2Vk";
    }

    [Fact]
    public async Task VIDAs_real_answer_shape_signs_in_with_the_token_claims()
    {
        _app.Vida.Route = null;
        var token = FakeJwt(new { sub = "2804", email = "test.user@example.test", id = "2804", Name = "TEST USER", EmployeeId = "1485",
            FacilityGroupId = "010266", FacilityId = "15", DoctorId = "1485", SESSIONID = "99999999", ClinicId = "1", exp = 1798379503 });
        _app.Vida.Answer = FakeVida.Json(new { success = true, access_token = token, refresh_token = "opaque-refresh-value", expiry_date = "2026-12-27T16:51:43+03:00" });
        var c = Client();
        var me = await (await c.PostAsJsonAsync("/api/auth/login", new { userName = "2804", password = "his-pass" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("TEST USER", me.GetProperty("displayName").GetString());

        var p = await c.GetFromJsonAsync<JsonElement>("/api/auth/profile");
        Assert.Equal(2804, p.GetProperty("memberId").GetInt32());
        Assert.Equal("VIDA's answer (jwt.id)", p.GetProperty("memberLookup").GetString());
        var vida = p.GetProperty("vida").EnumerateArray().ToDictionary(f => f.GetProperty("name").GetString()!, f => f.GetProperty("value").GetString());
        Assert.Equal("1485", vida["jwt.DoctorId"]);
        Assert.Equal("2026-12-27T16:51:43+03:00", vida["expiry_date"]);
        Assert.StartsWith("1798379503 (", vida["jwt.exp"]);
        Assert.False(vida.ContainsKey("jwt.SESSIONID"));
        Assert.DoesNotContain("opaque-refresh-value", p.GetRawText());
        Assert.DoesNotContain(token.Split('.')[1], p.GetRawText());
        Assert.DoesNotContain("99999999", p.GetRawText());
    }

    [Fact]
    public void A_role_object_is_one_role_with_its_id_and_name()
    {
        var r = VidaLogin.Parse(JsonDocument.Parse("""
            {"result":{"MemberID":"77","MemberName":"Nurse A","Roles":[{"RoleID":3,"RoleName":"Surgeon"},{"RoleID":9}],"role":"Viewer"}}
            """).RootElement);
        Assert.True(r.Ok);
        Assert.Equal(77, r.MemberId);
        Assert.Equal("Nurse A", r.DisplayName);
        Assert.Equal([new VidaRole("3", "Surgeon"), new VidaRole("9", null), new VidaRole(null, "Viewer")], r.Roles);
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

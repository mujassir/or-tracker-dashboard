using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OrTracker.Api.Auth;

namespace OrTracker.Tests;

/// <summary>
/// Roles are enforced: a HIS user signs in as admin or doctor by their SENTRY roles (global, or for this hospital), and one with
/// neither is refused. SENTRY is a fake here. Settings users have the role the settings give them.
/// </summary>
public sealed class RoleTests(RoleTests.App app) : IClassFixture<RoleTests.App>
{
    public sealed class FakeRoles : IHisRoleSource
    {
        public Dictionary<int, HisRole[]> Roles { get; } = new()
        {
            [7001] = [new("hospital", 15, 99999, "ADMINISTRATORS"), new("hospital", 15, 5, "OR COORDINATOR")],
            [6001] = [new("global", null, 100076, "MEDICAL ADMINISTRATOR")],
            [5001] = [new("hospital", 15, 23, "DOCTORS"), new("hospital", 15, 24, "HEAD DOCTORS")],
            [5002] = [new("hospital", 15, 23, "DOCTORS"), new("hospital", 18, 99999, "ADMINISTRATORS")],
            [5003] = [new("hospital", 18, 99999, "ADMINISTRATORS"), new("hospital", 99, 23, "DOCTORS")],
            [6002] = [new("hospital", 15, 4, "OR NURSE")],
            [5004] = [new("hospital", 15, 23, "DOCTORS")],
            [5005] = [new("hospital", 15, 23, "DOCTORS")],
            [5201] = [new("hospital", 15, 25, "EMERGENCY PHYSICIANS")],
            [5202] = [new("hospital", 15, 25, "EMERGENCY PHYSICIANS"), new("hospital", 15, 23, "DOCTORS")],
        };
        /// <summary>HIS_Doctor.MemberID links: member 5001 is doctor 1101, 5002 is 1102; 5004 is a doctor role with no link.</summary>
        public Dictionary<int, int> Doctors { get; } = new() { [5001] = 1101, [5002] = 1102, [5201] = 1201, [5202] = 1202 };
        public int Reads;

        public Task<HisRoleRead> ReadAsync(int memberId, CancellationToken ct)
        {
            Interlocked.Increment(ref Reads);
            if (memberId == 9000) throw new InvalidOperationException("SENTRY down");
            if (memberId == 9001) return Task.FromResult(new HisRoleRead([], ["roles: SELECT permission denied on SEC_ProjectMemberRole"], null));
            return Task.FromResult(new HisRoleRead(Roles.GetValueOrDefault(memberId, []), [], Doctors.TryGetValue(memberId, out var d) ? d : null));
        }
    }

    public sealed class App : WebApplicationFactory<Program>
    {
        public FakeRoles Sentry { get; } = new();
        private readonly string _data = Path.Combine(Path.GetTempPath(), "ortracker-tests-" + Guid.NewGuid().ToString("N"));

        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
            .UseSetting("DataFolder", _data).UseSetting("LogFolder", Path.Combine(_data, "logs"))
            .UseSetting("ConnectionStrings:His", "Server=127.0.0.1,1;Database=HISGENX;User Id=x;Password=x;Connect Timeout=1")
            .UseSetting("His:SetupId", "010266").UseSetting("His:ProjectId", "15")
            .UseSetting("Vida:ServerUrl", "https://vida.test/api")
            .UseSetting("Vida:Token:SigningKey", VidaAuthTests.Key)
            .UseSetting("Vida:EnforceRoles", "true")
            .UseSetting("Vida:AdminRoles:0", "99999").UseSetting("Vida:AdminRoles:1", "100076")
            .UseSetting("Vida:DoctorRoles:0", "23").UseSetting("Vida:DoctorRoles:1", "24")
            .UseSetting("Vida:ErDoctorRoles:0", "25")
            .UseSetting("Auth:Users:0:UserName", "test.admin").UseSetting("Auth:Users:0:Password", "a-pass").UseSetting("Auth:Users:0:Role", "admin").UseSetting("Auth:Users:0:DoctorId", "1102")
            .UseSetting("Auth:Users:1:UserName", "test.doctor").UseSetting("Auth:Users:1:Password", "d-pass").UseSetting("Auth:Users:1:Role", "doctor")
            .UseSetting("Auth:Users:1:DisplayName", "Test Doctor").UseSetting("Auth:Users:1:DoctorId", "1101")
            .UseSetting("Auth:Users:4:UserName", "test.nodoc").UseSetting("Auth:Users:4:Password", "n-pass").UseSetting("Auth:Users:4:Role", "doctor")
            .UseSetting("Auth:Users:2:UserName", "test.odd").UseSetting("Auth:Users:2:Password", "o-pass").UseSetting("Auth:Users:2:Role", "superuser")
            .UseSetting("Auth:Users:3:UserName", "test.empty").UseSetting("Auth:Users:3:Password", "").UseSetting("Auth:Users:3:Role", "admin")
            .ConfigureTestServices(s => s.AddSingleton<IHisRoleSource>(Sentry));

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { Directory.Delete(_data, true); } catch (IOException) { }
        }
    }

    private async Task<HttpResponseMessage> Session(int member) =>
        await VidaAuthTests.WithToken(app, VidaAuthTests.Token(id: member.ToString(), group: "010266", facility: "15")).PostAsync("/api/auth/session", null);

    /// <summary>What a request got past the role check with: HIS is not reachable here, so 503 means it was let in.</summary>
    [Theory]
    [InlineData(5201, "er", true, false)]     // an ER doctor
    [InlineData(5001, "or", false, true)]     // an OR doctor
    [InlineData(5202, "or,er", true, true)]   // both
    [InlineData(7001, "or,er", true, true)]   // an admin
    public async Task Doctors_have_the_pages_of_their_module_only(int member, string modules, bool er, bool or)
    {
        var me = await (await Session(member)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(modules, string.Join(",", me.GetProperty("modules").EnumerateArray().Select(m => m.GetString())));
        async Task<bool> In(string path)
        {
            var res = await VidaAuthTests.WithToken(app, VidaAuthTests.Token(id: member.ToString(), group: "010266", facility: "15")).GetAsync(path);
            Assert.True(res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.ServiceUnavailable, $"{path}: {res.StatusCode}");
            return res.StatusCode != HttpStatusCode.Forbidden;
        }
        Assert.Equal(er, await In("/api/er/board" + (member == 7001 ? "?doctorId=1201" : "")));
        Assert.Equal(er, await In("/api/er/patients" + (member == 7001 ? "?doctorId=1201" : "")));
        if (member != 7001) Assert.False(await In("/api/er/patients?doctorId=1203"));
        Assert.Equal(or, await In("/api/dashboard" + (member == 7001 ? "?doctorId=1101" : "")));
        Assert.Equal(member == 7001, await In("/api/er/kpi"));
        Assert.Equal(member == 7001, await In("/api/er/doctors"));
        if (member != 7001) Assert.False(await In("/api/er/board?doctorId=1203")); // another doctor's
    }

    [Theory]
    [InlineData(7001, "admin")]   // ADMINISTRATORS in this hospital
    [InlineData(6001, "admin")]   // MEDICAL ADMINISTRATOR, global
    [InlineData(5001, "doctor")]  // DOCTORS and HEAD DOCTORS
    [InlineData(5002, "doctor")]  // ADMINISTRATORS only in hospital 18: does not count here
    public async Task A_HIS_user_signs_in_with_the_role_their_HIS_roles_give(int member, string role)
    {
        var res = await Session(member);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(role, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString());
    }

    [Theory]
    [InlineData(5003, new[] { 99999, 23 }, new int[0])] // admin and doctor, but only in other hospitals
    [InlineData(6002, new int[0], new[] { 4 })]         // OR NURSE here
    [InlineData(4242, new int[0], new int[0])]          // no roles at all
    public async Task A_HIS_user_with_no_listed_role_is_told_so_with_their_roles(int member, int[] elsewhere, int[] here)
    {
        var res = await Session(member);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        var e = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
        Assert.Equal("NO_ROLE", e.GetProperty("code").GetString());
        Assert.Contains("contact the IT team", e.GetProperty("message").GetString());
        Assert.Equal(member.ToString(), e.GetProperty("userId").GetString());
        var roles = e.GetProperty("roles").EnumerateArray().ToList();
        Assert.Equal(here.Order(), roles.Where(r => r.GetProperty("thisHospital").GetBoolean()).Select(r => r.GetProperty("roleId").GetInt32()).Order());
        Assert.Equal(elsewhere.Order(), roles.Where(r => !r.GetProperty("thisHospital").GetBoolean()).Select(r => r.GetProperty("roleId").GetInt32()).Order());

        // Every other request: refused as before, with the reason.
        var other = await VidaAuthTests.WithToken(app, VidaAuthTests.Token(id: member.ToString())).GetAsync("/api/doctors");
        Assert.Equal(HttpStatusCode.Unauthorized, other.StatusCode);
        Assert.Contains("no admin or doctor role", other.Headers.GetValues("X-Auth-Error").Single());
    }

    [Theory]
    [InlineData(9000, "could not be read")]
    [InlineData(9001, "permission denied")]
    public async Task A_HIS_user_whose_roles_cannot_be_read_is_refused(int member, string reason)
    {
        var res = await Session(member);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains(reason, res.Headers.GetValues("X-Auth-Error").Single());
    }

    [Fact]
    public async Task The_role_is_kept_for_a_while_so_SENTRY_is_not_read_on_every_request()
    {
        var c = VidaAuthTests.WithToken(app, VidaAuthTests.Token(id: "6001"));
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/auth/me")).StatusCode);
        var reads = app.Sentry.Reads;
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(reads, app.Sentry.Reads);
    }

    [Theory]
    [InlineData("test.admin", "a-pass", "admin")]
    [InlineData("TEST.DOCTOR", "d-pass", "doctor")]
    [InlineData("admin", "123", "admin")]
    public async Task Settings_users_sign_in_with_their_role(string user, string password, string role)
    {
        var c = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var res = await c.PostAsJsonAsync("/api/auth/login", new { userName = user, password });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(role, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString());
        Assert.Equal(role, (await c.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("role").GetString());
        Assert.Equal(role == "admin", (await c.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("profile").GetBoolean()); // admins only
    }

    [Theory]
    [InlineData("test.doctor", "a-pass")] // another user's password
    [InlineData("test.odd", "o-pass")]    // not a role of this app
    [InlineData("test.empty", "")]        // no password set
    [InlineData("test.nodoc", "n-pass")]  // a doctor with no DoctorId
    public async Task Settings_users_need_their_own_password_and_a_known_role(string user, string password)
    {
        var res = await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { userName = user, password });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task A_doctor_is_linked_to_their_HIS_doctor_or_refused()
    {
        var me = await (await Session(5001)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1101, me.GetProperty("doctorId").GetInt32());

        // No HIS_Doctor link: the token's DoctorId is used.
        var c = VidaAuthTests.WithToken(app, VidaAuthTests.Token(id: "5005", doctorId: "1105"));
        Assert.Equal(1105, (await c.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("doctorId").GetInt32());

        // Neither: refused.
        var res = await Session(5004);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("not linked to a HIS doctor", res.Headers.GetValues("X-Auth-Error").Single());

        // An admin has no doctor of their own.
        Assert.False((await (await Session(7001)).Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("doctorId", out var d) && d.ValueKind == JsonValueKind.Number);
    }

    private async Task<HttpClient> SettingsDoctor()
    {
        var c = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/auth/login", new { userName = "test.doctor", password = "d-pass" })).StatusCode);
        return c;
    }

    public static TheoryData<string> Doctors() => new() { "HIS", "settings" };

    private async Task<HttpClient> Doctor(string kind) =>
        kind == "HIS" ? VidaAuthTests.WithToken(app, VidaAuthTests.Token(id: "5001")) : await SettingsDoctor();

    [Theory]
    [MemberData(nameof(Doctors))]
    public async Task A_doctor_cannot_see_another_doctors_data(string kind)
    {
        var c = await Doctor(kind);
        foreach (var url in new[] { "/api/dashboard?doctorId=1102", "/api/patients?doctorId=1102", "/api/missed?doctorId=1102",
                                    "/api/journey?doctorId=1102&reservationId=1", "/api/or-book?doctorId=1102", "/api/dashboard/surgeries?doctorId=1102" })
        {
            var res = await c.GetAsync(url);
            Assert.True(res.StatusCode == HttpStatusCode.Forbidden, $"{url}: {res.StatusCode}");
            Assert.Contains("your own data", await res.Content.ReadAsStringAsync());
        }
    }

    [Theory]
    [MemberData(nameof(Doctors))]
    public async Task A_doctor_cannot_use_the_admin_pages(string kind)
    {
        var c = await Doctor(kind);
        foreach (var url in new[] { "/api/doctors", "/api/missed/doctors", "/api/management", "/api/management?doctorId=1101", "/api/health" })
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(url)).StatusCode);
        // The Profile page is for admins; who they are still works.
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/auth/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/auth/me")).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Doctors))]
    public async Task A_doctors_own_data_goes_through_with_or_without_the_doctorId(string kind)
    {
        var c = await Doctor(kind);
        // HIS is not reachable here: getting past the doctor check ends in 503 (HIS down), not 403 (refused) or 400 (no doctor).
        foreach (var url in new[] { "/api/dashboard?doctorId=1101", "/api/dashboard", "/api/patients", "/api/missed", "/api/or-book" })
        {
            var res = await c.GetAsync(url);
            Assert.True(res.StatusCode == HttpStatusCode.ServiceUnavailable, $"{url}: {res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        }
    }

    [Fact]
    public async Task An_admin_is_not_limited()
    {
        var c = VidaAuthTests.WithToken(app, VidaAuthTests.Token(id: "7001"));
        foreach (var url in new[] { "/api/dashboard?doctorId=1102", "/api/doctors", "/api/management" })
            Assert.NotEqual(HttpStatusCode.Forbidden, (await c.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/dashboard")).StatusCode); // an admin picks the doctor
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/auth/profile")).StatusCode);
    }

    [Fact]
    public async Task An_admin_who_is_a_doctor_has_their_doctor_and_is_still_not_limited()
    {
        var c = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var me = await (await c.PostAsJsonAsync("/api/auth/login", new { userName = "test.admin", password = "a-pass" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("admin", me.GetProperty("role").GetString());
        Assert.Equal(1102, me.GetProperty("doctorId").GetInt32());
        foreach (var url in new[] { "/api/dashboard?doctorId=1101", "/api/doctors", "/api/missed/doctors" })
            Assert.NotEqual(HttpStatusCode.Forbidden, (await c.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/dashboard")).StatusCode); // not pinned: the page sends the doctor
    }
}

/// <summary>Auth:ProfilePage turns the admin's Profile page on (default) or off.</summary>
public sealed class ProfilePageTests
{
    private sealed class App(bool? on) : WebApplicationFactory<Program>
    {
        private readonly string _data = Path.Combine(Path.GetTempPath(), "ortracker-tests-" + Guid.NewGuid().ToString("N"));
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("DataFolder", _data).UseSetting("LogFolder", Path.Combine(_data, "logs")).UseSetting("Vida:ServerUrl", "");
            if (on is { } v) builder.UseSetting("Auth:ProfilePage", v ? "true" : "false");
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { Directory.Delete(_data, true); } catch (IOException) { }
        }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task The_profile_page_follows_the_setting(bool? setting, bool open)
    {
        using var app = new App(setting);
        var c = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var me = await (await c.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = "123" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(open, me.GetProperty("profile").GetBoolean());
        Assert.Equal(open, (await c.GetFromJsonAsync<JsonElement>("/api/auth/status")).GetProperty("user").GetProperty("profile").GetBoolean());
        Assert.Equal(open ? HttpStatusCode.OK : HttpStatusCode.NotFound, (await c.GetAsync("/api/auth/profile")).StatusCode);
    }
}

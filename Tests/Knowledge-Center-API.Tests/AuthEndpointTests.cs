using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Knowledge_Center_API.Services.Core;

namespace Knowledge_Center_API.Tests
{
    /*
     * Passkey sign-in, sessions and the CSRF guard. A real passkey needs a real
     * authenticator, so the ceremonies are tested up to the options they hand the
     * browser; everything around them (setup codes, sessions, devices) is tested fully.
     */
    public class AuthDbFixture : IDisposable
    {
        public TestApiFactory Factory { get; } = new();

        public AuthDbFixture()
        {
            if (string.IsNullOrWhiteSpace(TestDatabase.ConnectionString)) return;
            TestDatabase.Reset();
        }

        public void Dispose() => Factory.Dispose();
    }

    [Collection(DatabaseCollection.Name)]
    public class AuthEndpointTests : IClassFixture<AuthDbFixture>
    {
        private readonly AuthDbFixture _fx;

        public AuthEndpointTests(AuthDbFixture fx)
        {
            _fx = fx;
            if (!string.IsNullOrWhiteSpace(TestDatabase.ConnectionString))
                TestDatabase.Scalar(@"WITH ""P"" AS (DELETE FROM ""Passkeys"" RETURNING 1),
                                           ""S"" AS (DELETE FROM ""SetupCodes"" RETURNING 1)
                                      SELECT 0;");
        }

        private UserService Users => new(new DataAccess.Database(TestDatabase.ConnectionString));

        [DbFact]
        public async Task SignedOut_IsRejected()
        {
            var client = _fx.Factory.CreateKcClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/kc/api/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/kc/api/domains")).StatusCode);
        }

        [DbFact]
        public async Task SignedIn_MeAndLogout()
        {
            var client = _fx.Factory.CreateSignedInClient();
            var me = await client.GetFromJsonAsync<JsonElement>("/kc/api/auth/me");
            Assert.False(me.GetProperty("IsDemo").GetBoolean());

            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/kc/api/auth/logout", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/kc/api/auth/me")).StatusCode);
        }

        [DbFact]
        public async Task Writes_NeedTheCsrfHeader()
        {
            var client = _fx.Factory.CreateSignedInClient();
            client.DefaultRequestHeaders.Remove("X-KC");
            var res = await client.PostAsJsonAsync("/kc/api/domains", new { DomainName = "x", DomainDescription = "x", DomainStatus = "Active" });
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            Assert.Contains("X-KC", await res.Content.ReadAsStringAsync());
        }

        [DbFact]
        public async Task LoginOptions_AskForUserVerificationWithNoUsername()
        {
            var res = await _fx.Factory.CreateKcClient().PostAsync("/kc/api/auth/login/options", null);
            var body = await res.Content.ReadFromJsonAsync<JsonElement>();
            var options = body.GetProperty("Options");

            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.False(string.IsNullOrEmpty(body.GetProperty("CeremonyId").GetString()));
            Assert.False(string.IsNullOrEmpty(options.GetProperty("challenge").GetString()));
            Assert.Equal("localhost", options.GetProperty("rpId").GetString());
            Assert.Equal("required", options.GetProperty("userVerification").GetString());
            Assert.Equal(0, options.TryGetProperty("allowCredentials", out var allowed) ? allowed.GetArrayLength() : 0);
        }

        [DbFact]
        public async Task Login_WithAnExpiredCeremony_IsRejected()
        {
            var res = await _fx.Factory.CreateKcClient().PostAsJsonAsync("/kc/api/auth/login", new
            {
                CeremonyId = "nope",
                Credential = new { id = "AA", rawId = "AA", type = "public-key", response = new { authenticatorData = "AA", clientDataJSON = "AA", signature = "AA" } },
            });
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        [DbFact]
        public async Task RegisterOptions_NeedAValidSetupCode()
        {
            var client = _fx.Factory.CreateKcClient();
            Assert.Equal(HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/kc/api/auth/register/options", new { SetupCode = (string?)null })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/kc/api/auth/register/options", new { SetupCode = "ABCD-EFGH" })).StatusCode);
        }

        [DbFact]
        public async Task SetupCode_FromASignedInUser_StartsRegistrationForThem()
        {
            var signedIn = _fx.Factory.CreateSignedInClient();
            var issued = await (await signedIn.PostAsync("/kc/api/auth/setup-code", null)).Content.ReadFromJsonAsync<JsonElement>();
            var code = issued.GetProperty("Code").GetString()!;
            Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}$", code);

            // Typed on another device, in lower case and without the dash.
            var res = await _fx.Factory.CreateKcClient().PostAsJsonAsync("/kc/api/auth/register/options",
                new { SetupCode = code.Replace("-", "").ToLowerInvariant() });
            var options = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("Options");

            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal("dev", options.GetProperty("user").GetProperty("name").GetString());
            Assert.Equal("required", options.GetProperty("authenticatorSelection").GetProperty("residentKey").GetString());
        }

        [DbFact]
        public void SetupCode_WorksOnceAndNotAfterExpiry()
        {
            var user = Users.GetAllUsers().FirstOrDefault() ?? Users.CreateUser("dev");
            var code = Users.IssueSetupCode(user.Id);

            var found = Users.FindValidSetupCode(code);
            Assert.NotNull(found);
            Assert.True(Users.SpendSetupCode(found!.Value.SetupCodeId));
            Assert.False(Users.SpendSetupCode(found.Value.SetupCodeId));
            Assert.Null(Users.FindValidSetupCode(code));

            var expired = Users.IssueSetupCode(user.Id);
            TestDatabase.Scalar(@"UPDATE ""SetupCodes"" SET ""ExpiresAt"" = now() - interval '1 minute' WHERE ""UsedAt"" IS NULL; SELECT 0;");
            Assert.Null(Users.FindValidSetupCode(expired));
        }

        [DbFact]
        public async Task Passkeys_ListAndRemoveButNeverTheLastOne()
        {
            var client = _fx.Factory.CreateSignedInClient();
            var user = Users.GetUserByUsername("dev")!;
            int first = AddFakePasskey(user.Id, "Phone");
            int second = AddFakePasskey(user.Id, "Laptop");

            var list = await client.GetFromJsonAsync<JsonElement>("/kc/api/auth/passkeys");
            Assert.Equal(["Phone", "Laptop"], list.EnumerateArray().Select(p => p.GetProperty("Name").GetString()));

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/kc/api/auth/passkeys/{first}")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/kc/api/auth/passkeys/{second}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/kc/api/auth/passkeys/999999")).StatusCode);
        }

        [DbFact]
        public void Migration_GaveTheUserAHandleAndDroppedThePassword()
        {
            Assert.Equal(0, TestDatabase.Scalar(@"SELECT COUNT(*) FROM information_schema.columns
                WHERE table_name = 'Users' AND column_name = 'PasswordHash';"));
            Assert.Equal(1, TestDatabase.Scalar(@"SELECT COUNT(*) FROM information_schema.columns
                WHERE table_name = 'Users' AND column_name = 'UserHandle' AND is_nullable = 'NO';"));
        }

        private int AddFakePasskey(int userId, string name) => Users.AddPasskey(new Models.Auth.Passkey
        {
            UserId = userId,
            CredentialId = Guid.NewGuid().ToByteArray(),
            PublicKey = [1, 2, 3],
            Name = name,
        });
    }

    /*
     * Demo mode never touches the database, so these run with or without KC_TEST_DB.
     */
    public class AuthDemoModeTests : IClassFixture<TestApiFactory>
    {
        private readonly HttpClient _client;

        public AuthDemoModeTests(TestApiFactory factory)
        {
            _client = factory.CreateDemoClient();
        }

        [Fact]
        public async Task Demo_IsADemoSessionThatCannotManageDevices()
        {
            var me = await _client.GetFromJsonAsync<JsonElement>("/kc/api/auth/me");
            Assert.True(me.GetProperty("IsDemo").GetBoolean());

            Assert.Empty((await _client.GetFromJsonAsync<JsonElement>("/kc/api/auth/passkeys")).EnumerateArray());
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.PostAsync("/kc/api/auth/setup-code", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.DeleteAsync("/kc/api/auth/passkeys/1")).StatusCode);
        }

        [Fact]
        public async Task Demo_CannotRegisterAPasskeyWithoutACode()
        {
            var res = await _client.PostAsJsonAsync("/kc/api/auth/register/options", new { SetupCode = (string?)null });
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }
    }
}

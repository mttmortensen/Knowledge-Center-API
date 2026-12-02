using Microsoft.AspNetCore.Mvc.Testing;

namespace Knowledge_Center_API.Tests
{
    /*
     * Boots the real API in-process (as Development, so /api/auth/dev-login exists).
     * Program.cs reads KC_UPLOAD_DIR, KC_KEYS_DIR and the connection string from the
     * environment, so they're set before it starts. Without KC_TEST_DB the connection
     * string points nowhere, which is fine for demo-mode tests: they never touch the
     * database.
     */
    public class TestApiFactory : WebApplicationFactory<Program>
    {
        public TestApiFactory()
        {
            Environment.SetEnvironmentVariable("KC_UPLOAD_DIR", Path.Combine(Path.GetTempPath(), "kc-learn-tests-uploads"));
            Environment.SetEnvironmentVariable("KC_KEYS_DIR", Path.Combine(Path.GetTempPath(), "kc-tests-keys"));
            Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection",
                TestDatabase.ConnectionString ?? "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none");
        }

        /// <summary>
        /// A client signed in as a real user (via the Development-only sign-in, which
        /// creates a "dev" user in the test database). It keeps the session cookie and
        /// sends the X-KC header the CSRF guard wants on writes. Without KC_TEST_DB
        /// there's no database to sign in against, so the client stays signed out
        /// (the DB-backed tests are skipped then anyway).
        /// </summary>
        public HttpClient CreateSignedInClient()
        {
            var client = CreateKcClient();
            if (!string.IsNullOrWhiteSpace(TestDatabase.ConnectionString))
                client.PostAsync("/kc/api/auth/dev-login", null).GetAwaiter().GetResult().EnsureSuccessStatusCode();
            return client;
        }

        /// <summary>A client in a demo session.</summary>
        public HttpClient CreateDemoClient()
        {
            var client = CreateKcClient();
            client.PostAsync("/kc/api/auth/demo", null).GetAwaiter().GetResult().EnsureSuccessStatusCode();
            return client;
        }

        /// <summary>A signed-out client that still passes the CSRF guard.</summary>
        public HttpClient CreateKcClient()
        {
            var client = CreateClient();
            client.DefaultRequestHeaders.Add("X-KC", "1");
            return client;
        }
    }
}

using System.Security.Claims;
using Knowledge_Center_API.Models.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Knowledge_Center_API.Services.Security
{
    /// <summary>
    /// The signed-in session is a cookie (kc.session), set once a passkey checks out
    /// or demo mode starts. These helpers write and read its claims.
    /// </summary>
    public static class CurrentUser
    {
        /// <summary>The passkey that started this session; removing it ends the session.</summary>
        public const string PasskeyClaim = "passkey";

        /// <summary>Marks a demo session: reads are canned data, writes are faked.</summary>
        public const string DemoClaim = "demo";

        public static readonly TimeSpan DemoLifetime = TimeSpan.FromMinutes(30);

        public static bool IsDemo(this ClaimsPrincipal principal) => principal.HasClaim(DemoClaim, "true");

        /// <summary>The signed-in (non-demo) user's id, or null.</summary>
        public static int? UserId(this ClaimsPrincipal principal) =>
            !principal.IsDemo() && int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        public static int? PasskeyId(this ClaimsPrincipal principal) =>
            int.TryParse(principal.FindFirstValue(PasskeyClaim), out var id) ? id : null;

        /// <summary>Signs in as the user, for as long as the passkey exists (see Program.cs).</summary>
        public static Task SignInAsync(HttpContext http, User user, int? passkeyId)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new(ClaimTypes.Name, user.Username),
            };
            if (passkeyId is { } id)
                claims.Add(new Claim(PasskeyClaim, id.ToString()));

            return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
                new AuthenticationProperties { IsPersistent = true });
        }

        /// <summary>A throwaway demo session: no user, no passkey, gone after 30 minutes.</summary>
        public static Task SignInDemoAsync(HttpContext http)
        {
            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "demo-user"),
                new Claim(ClaimTypes.Name, "Demo"),
                new Claim(DemoClaim, "true"),
            ], CookieAuthenticationDefaults.AuthenticationScheme);

            return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity),
                new AuthenticationProperties
                {
                    // Not persistent: the cookie goes when the browser closes, or after 30 minutes.
                    IsPersistent = false,
                    ExpiresUtc = DateTimeOffset.UtcNow.Add(DemoLifetime),
                    AllowRefresh = false,
                });
        }
    }
}

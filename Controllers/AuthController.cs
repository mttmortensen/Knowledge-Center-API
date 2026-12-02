using System.Security.Cryptography;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Knowledge_Center_API.Models.Auth;
using Knowledge_Center_API.Services.Core;
using Knowledge_Center_API.Services.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace Knowledge_Center_API.Controllers
{
    /// <summary>
    /// Passkey sign-in, plus demo mode. Each passkey ceremony is two calls:
    /// <c>…/options</c> hands the browser a challenge (with a <c>CeremonyId</c> to send
    /// back), the browser asks for Face ID / Windows Hello / a fingerprint, and the second
    /// call verifies the result and sets the session cookie. Registering needs a setup
    /// code, unless you're already signed in and adding another device.
    /// </summary>
    [ApiController]
    [Route("api/auth")]
    public class AuthController : ControllerBase
    {
        private static readonly TimeSpan CeremonyLifetime = TimeSpan.FromMinutes(5);

        private record RegistrationCeremony(string OptionsJson, int UserId, int? SetupCodeId);
        private record LoginCeremony(string OptionsJson);

        public record RegisterOptionsRequest(string? SetupCode);
        public record RegisterRequest(string CeremonyId, string? DeviceName, AuthenticatorAttestationRawResponse Credential);
        public record LoginRequest(string CeremonyId, AuthenticatorAssertionRawResponse Credential);
        public record CeremonyResponse(string CeremonyId, JsonElement Options);
        public record MeResponse(string Username, bool IsDemo);
        public record PasskeyDto(int PasskeyId, string? Name, DateTime CreatedAt, DateTime? LastUsedAt, bool IsCurrent);
        public record SetupCodeResponse(string Code, DateTime ExpiresAt);

        private readonly UserService _users;
        private readonly IFido2 _fido2;
        private readonly IMemoryCache _cache;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<AuthController> _logger;

        public AuthController(UserService users, IFido2 fido2, IMemoryCache cache,
            IWebHostEnvironment env, ILogger<AuthController> logger)
        {
            _users = users;
            _fido2 = fido2;
            _cache = cache;
            _env = env;
            _logger = logger;
        }

        /* ===================== REGISTER A PASSKEY ===================== */

        /// <summary>Starts enrolling a passkey: with a setup code, or as the signed-in user.</summary>
        /// <response code="200">The options to pass to navigator.credentials.create().</response>
        /// <response code="400">Missing, wrong, used or expired setup code.</response>
        [HttpPost("register/options")]
        public ActionResult<CeremonyResponse> RegisterOptions([FromBody] RegisterOptionsRequest body)
        {
            if (!RateLimiter.IsAllowed(HttpContext))
                return TooManyRequests();

            User? user;
            int? setupCodeId = null;
            if (!string.IsNullOrWhiteSpace(body.SetupCode))
            {
                if (_users.FindValidSetupCode(body.SetupCode) is not { } code)
                    return BadRequest(new { message = "That setup code is wrong, used or expired." });
                user = _users.GetUser(code.UserId);
                setupCodeId = code.SetupCodeId;
            }
            else if (User.UserId() is { } signedIn)
                user = _users.GetUser(signedIn);
            else
                return BadRequest(new { message = "A setup code is needed to register a passkey." });

            if (user is null)
                return BadRequest(new { message = "That user no longer exists." });

            var existing = _users.GetPasskeys(user.Id)
                .Select(p => new PublicKeyCredentialDescriptor(p.CredentialId)).ToList();

            var options = _fido2.RequestNewCredential(new RequestNewCredentialParams
            {
                User = new Fido2User { Id = user.UserHandle, Name = user.Username, DisplayName = user.Username },
                ExcludeCredentials = existing,
                // A discoverable credential is what lets sign-in skip the username entirely,
                // and requiring user verification is what makes it Face ID / fingerprint / PIN.
                AuthenticatorSelection = new AuthenticatorSelection
                {
                    ResidentKey = ResidentKeyRequirement.Required,
                    UserVerification = UserVerificationRequirement.Required,
                },
                AttestationPreference = AttestationConveyancePreference.None,
            });

            var json = options.ToJson();
            var ceremonyId = NewCeremonyId();
            _cache.Set(CacheKey(ceremonyId), new RegistrationCeremony(json, user.Id, setupCodeId), CeremonyLifetime);
            return Ok(new CeremonyResponse(ceremonyId, JsonDocument.Parse(json).RootElement));
        }

        /// <summary>Finishes enrolling a passkey and signs in with it.</summary>
        /// <response code="200">Registered and signed in.</response>
        /// <response code="400">The ceremony expired or the passkey didn't verify.</response>
        [HttpPost("register")]
        public async Task<ActionResult<MeResponse>> Register([FromBody] RegisterRequest body, CancellationToken ct)
        {
            if (!RateLimiter.IsAllowed(HttpContext))
                return TooManyRequests();

            if (!_cache.TryGetValue(CacheKey(body.CeremonyId), out RegistrationCeremony? ceremony) || ceremony is null)
                return BadRequest(new { message = "That took too long. Start again." });
            _cache.Remove(CacheKey(body.CeremonyId));

            RegisteredPublicKeyCredential credential;
            try
            {
                credential = await _fido2.MakeNewCredentialAsync(new MakeNewCredentialParams
                {
                    AttestationResponse = body.Credential,
                    OriginalOptions = CredentialCreateOptions.FromJson(ceremony.OptionsJson),
                    IsCredentialIdUniqueToUserCallback = (args, _) =>
                        Task.FromResult(!_users.CredentialIdExists(args.CredentialId)),
                }, ct);
            }
            catch (Fido2VerificationException e)
            {
                return BadRequest(new { message = $"The passkey couldn't be verified: {e.Message}" });
            }

            // Spend the code now, so the same one can't enrol a second device.
            if (ceremony.SetupCodeId is { } codeId && !_users.SpendSetupCode(codeId))
                return BadRequest(new { message = "That setup code has already been used." });

            var user = _users.GetUser(ceremony.UserId);
            if (user is null)
                return BadRequest(new { message = "That user no longer exists." });

            var deviceName = body.DeviceName?.Trim();
            int passkeyId = _users.AddPasskey(new Passkey
            {
                UserId = user.Id,
                CredentialId = credential.Id,
                PublicKey = credential.PublicKey,
                SignCount = credential.SignCount,
                Transports = credential.Transports is { Length: > 0 } t ? string.Join(",", t) : null,
                Name = string.IsNullOrEmpty(deviceName) ? null : deviceName[..Math.Min(100, deviceName.Length)],
            });

            await CurrentUser.SignInAsync(HttpContext, user, passkeyId);
            return Ok(new MeResponse(user.Username, false));
        }

        /* ===================== SIGN IN ===================== */

        /// <summary>Starts a passkey sign-in. No username: the device offers its passkeys for this site.</summary>
        [HttpPost("login/options")]
        public ActionResult<CeremonyResponse> LoginOptions()
        {
            if (!RateLimiter.IsAllowed(HttpContext))
                return TooManyRequests();

            var options = _fido2.GetAssertionOptions(new GetAssertionOptionsParams
            {
                AllowedCredentials = [],
                UserVerification = UserVerificationRequirement.Required,
            });
            var json = options.ToJson();
            var ceremonyId = NewCeremonyId();
            _cache.Set(CacheKey(ceremonyId), new LoginCeremony(json), CeremonyLifetime);
            return Ok(new CeremonyResponse(ceremonyId, JsonDocument.Parse(json).RootElement));
        }

        /// <summary>Verifies a passkey sign-in and sets the session cookie.</summary>
        /// <response code="200">Signed in.</response>
        /// <response code="400">The ceremony expired.</response>
        /// <response code="401">Unknown passkey, or it didn't verify.</response>
        [HttpPost("login")]
        public async Task<ActionResult<MeResponse>> Login([FromBody] LoginRequest body, CancellationToken ct)
        {
            if (!RateLimiter.IsAllowed(HttpContext))
                return TooManyRequests();

            if (!_cache.TryGetValue(CacheKey(body.CeremonyId), out LoginCeremony? ceremony) || ceremony is null)
                return BadRequest(new { message = "That sign-in took too long. Try again." });
            _cache.Remove(CacheKey(body.CeremonyId));

            var passkey = _users.GetPasskeyByCredentialId(body.Credential.RawId);
            var user = passkey is null ? null : _users.GetUser(passkey.UserId);
            if (passkey is null || user is null)
                return Unauthorized(new { message = "This passkey isn't registered with Knowledge Center." });

            VerifyAssertionResult result;
            try
            {
                result = await _fido2.MakeAssertionAsync(new MakeAssertionParams
                {
                    AssertionResponse = body.Credential,
                    OriginalOptions = AssertionOptions.FromJson(ceremony.OptionsJson),
                    StoredPublicKey = passkey.PublicKey,
                    StoredSignatureCounter = passkey.SignCount,
                    IsUserHandleOwnerOfCredentialIdCallback = (args, _) =>
                        Task.FromResult(args.UserHandle.AsSpan().SequenceEqual(user.UserHandle)),
                }, ct);
            }
            catch (Fido2VerificationException e)
            {
                return Unauthorized(new { message = $"The passkey couldn't be verified: {e.Message}" });
            }

            _users.RecordPasskeyUse(passkey.PasskeyId, result.SignCount);
            await CurrentUser.SignInAsync(HttpContext, user, passkey.PasskeyId);
            return Ok(new MeResponse(user.Username, false));
        }

        /// <summary>Starts a 30-minute demo session: canned data, writes are faked.</summary>
        [HttpPost("demo")]
        public async Task<ActionResult<MeResponse>> DemoLogin()
        {
            if (!RateLimiter.IsAllowed(HttpContext))
                return TooManyRequests();

            await CurrentUser.SignInDemoAsync(HttpContext);
            return Ok(new MeResponse("Demo", true));
        }

        /* ===================== SESSION ===================== */

        /// <summary>Ends the session (clears the cookie).</summary>
        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return NoContent();
        }

        /// <summary>Who is signed in.</summary>
        /// <response code="200">The signed-in user (or demo).</response>
        /// <response code="401">Not signed in.</response>
        [HttpGet("me")]
        [RequireToken]
        public ActionResult<MeResponse> Me()
        {
            if (User.IsDemo())
                return Ok(new MeResponse("Demo", true));

            var user = User.UserId() is { } id ? _users.GetUser(id) : null;
            if (user is null)
                return Unauthorized(new { message = "Not signed in." });
            return Ok(new MeResponse(user.Username, false));
        }

        /* ===================== YOUR DEVICES ===================== */

        /// <summary>Your passkeys, oldest first. IsCurrent marks the one this session signed in with.</summary>
        [HttpGet("passkeys")]
        [RequireToken]
        public ActionResult<List<PasskeyDto>> Passkeys()
        {
            if (User.IsDemo())
                return Ok(new List<PasskeyDto>());
            if (User.UserId() is not { } userId)
                return Unauthorized(new { message = "Not signed in." });

            var current = User.PasskeyId();
            return Ok(_users.GetPasskeys(userId)
                .Select(p => new PasskeyDto(p.PasskeyId, p.Name, p.CreatedAt, p.LastUsedAt, p.PasskeyId == current))
                .ToList());
        }

        /// <summary>Removes a passkey. Any session it started ends with it.</summary>
        /// <response code="204">Removed.</response>
        /// <response code="404">No such passkey of yours.</response>
        /// <response code="409">It's your only passkey.</response>
        [HttpDelete("passkeys/{id:int}")]
        [RequireToken]
        public IActionResult DeletePasskey(int id)
        {
            if (User.IsDemo())
                return StatusCode(403, new { message = "This action is disabled in demo mode." });
            if (User.UserId() is not { } userId)
                return Unauthorized(new { message = "Not signed in." });

            if (!_users.GetPasskeys(userId).Any(p => p.PasskeyId == id))
                return NotFound(new { message = "Passkey not found." });
            if (_users.CountPasskeys(userId) == 1)
                return Conflict(new { message = "That's your only passkey; add another before removing it." });

            _users.DeletePasskey(userId, id);
            return NoContent();
        }

        /// <summary>A one-time code for yourself, to enrol a device that doesn't sync your passkeys.</summary>
        [HttpPost("setup-code")]
        [RequireToken]
        public ActionResult<SetupCodeResponse> SetupCode()
        {
            if (User.IsDemo())
                return StatusCode(403, new { message = "This action is disabled in demo mode." });
            if (User.UserId() is not { } userId)
                return Unauthorized(new { message = "Not signed in." });

            var code = _users.IssueSetupCode(userId);
            return Ok(new SetupCodeResponse(code, DateTime.UtcNow.Add(UserService.SetupCodeLifetime)));
        }

        /* ===================== DEVELOPMENT ONLY ===================== */

        /// <summary>
        /// Development only: sign in as a user without a passkey (creating "dev" if there are
        /// no users), for local work, Swagger and the endpoint tests. 404 everywhere else.
        /// </summary>
        [HttpPost("dev-login")]
        [ApiExplorerSettings(IgnoreApi = true)]
        public async Task<ActionResult<MeResponse>> DevLogin([FromQuery] string? username)
        {
            if (!_env.IsDevelopment())
                return NotFound();

            var user = string.IsNullOrWhiteSpace(username)
                ? _users.GetAllUsers().FirstOrDefault()
                : _users.GetUserByUsername(username);
            user ??= _users.CreateUser(string.IsNullOrWhiteSpace(username) ? "dev" : username);

            _logger.LogWarning("Development sign-in as {Username} without a passkey", user.Username);
            await CurrentUser.SignInAsync(HttpContext, user, passkeyId: null);
            return Ok(new MeResponse(user.Username, false));
        }

        private ObjectResult TooManyRequests() =>
            StatusCode(429, new { message = "Rate limit exceeded. Try again later." });

        private static string NewCeremonyId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        private static string CacheKey(string ceremonyId) => $"webauthn:{ceremonyId}";
    }
}

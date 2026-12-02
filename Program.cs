using Knowledge_Center_API.Services.Core;
using Knowledge_Center_API.Services.Security;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.FileProviders;
using Microsoft.OpenApi.Models;

namespace Knowledge_Center_API
{
    public class Program
    {
        public static void Main(string[] args)
        {
            // `dotnet Knowledge-Center-API.dll setup-code [username]` prints a one-time code
            // for enrolling a passkey (creating the user if needed). It's not a web request,
            // so it's pulled out of args before the host sees them. See deploy/setup-code.sh.
            string? setupCodeFor = null;
            bool isSetupCode = args.Length > 0 && args[0] == "setup-code";
            if (isSetupCode)
            {
                setupCodeFor = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : null;
                args = args.Skip(setupCodeFor is null ? 1 : 2).ToArray();
            }

            var builder = WebApplication.CreateBuilder(args);

            if (isSetupCode)
            {
                Environment.ExitCode = PrintSetupCode(builder.Configuration, setupCodeFor);
                return;
            }

            /* =======================================================
             * KESTREL CONFIGURATION
             * ======================================================= */
            builder.WebHost.ConfigureKestrel((context, options) =>
            {
                options.Configure(context.Configuration.GetSection("Kestrel"));
            });

            /* =======================================================
             * APPLICATION TIME ZONE
             * Timestamp columns are naive, so the app — not the host's TZ
             * setting — decides what wall clock they're recorded in. Must run
             * before anything reads AppClock (including DemoData's initializer).
             * ======================================================= */
            Services.Core.AppClock.Configure(builder.Configuration["AppTimeZone"]);

            /* =======================================================
             * DATABASE SETUP
             * ======================================================= */
            var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
            builder.Services.AddSingleton(new DataAccess.Database(connectionString));

            /* =======================================================
             * IMAGE UPLOAD STORAGE
             * KC_UPLOAD_DIR should be set in production (e.g. a dedicated
             * directory on MRTN-LAPPS's disk). Falls back to a local
             * "uploads" folder next to the app for development.
             * ======================================================= */
            var uploadDirectory = Environment.GetEnvironmentVariable("KC_UPLOAD_DIR")
                ?? Path.Combine(AppContext.BaseDirectory, "uploads");

            /* =======================================================
             * DEPENDENCY INJECTION (SERVICES)
             * ======================================================= */
            builder.Services.AddScoped<Services.Core.KnowledgeNodeService>();
            builder.Services.AddScoped<Services.Core.DomainService>();
            builder.Services.AddScoped<Services.Core.LogEntryService>();
            builder.Services.AddScoped<Services.Core.TagService>();
            builder.Services.AddScoped<Services.Core.UserService>();
            builder.Services.AddScoped<Services.Core.ActionService>();
            builder.Services.AddScoped<Services.Core.StatsService>();
            builder.Services.AddScoped<Services.Core.LearnService>();
            builder.Services.AddScoped<Services.Core.TrackingService>();
            builder.Services.AddScoped<Services.Core.SeasonService>();
            builder.Services.AddSingleton(new Services.Core.ImageService(uploadDirectory));

            /* =======================================================
             * FORWARDED HEADERS (reverse proxy)
             * Without this, Connection.RemoteIpAddress is always the proxy's
             * own IP, which breaks per-client rate limiting.
             * ======================================================= */
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                // The reverse proxy isn't on a fixed, known address, so clear the default
                // known-proxy allowlist. Only do this because the app is not directly
                // internet-facing (it always sits behind our proxy) — if that ever
                // changes, restrict KnownProxies/KnownNetworks instead of clearing them.
                options.KnownNetworks.Clear();
                options.KnownProxies.Clear();
            });

            /* =======================================================
             * CORS CONFIGURATION
             * ======================================================= */
            const string KCFrontendCors = "KCFrontendCors";
            builder.Services.AddCors(options =>
            {
                options.AddPolicy(name: KCFrontendCors, policy =>
                {
                    policy.WithOrigins(
                        "https://kc.mortensens.cc",
                        "http://localhost:8081",
                        "http://localhost:3000",
                        "http://localhost:5173"
                    )
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials();
                });
            });

            /* =======================================================
             * SESSIONS (cookie) + PASSKEYS
             * A session is an HttpOnly cookie, set once a passkey checks out
             * (or demo mode starts). kc.mortensens.cc and api.mortensens.cc are
             * the same site, so SameSite=Lax still sends it on the web app's
             * fetches. The cookie is encrypted with Data Protection keys kept on
             * disk (KC_KEYS_DIR), so restarts and deploys don't sign anyone out.
             * ======================================================= */
            var keysDirectory = Environment.GetEnvironmentVariable("KC_KEYS_DIR")
                ?? Path.Combine(AppContext.BaseDirectory, "keys");
            builder.Services.AddDataProtection()
                .SetApplicationName("Knowledge-Center-API")
                .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));

            builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(options =>
                {
                    options.Cookie.Name = "kc.session";
                    options.Cookie.HttpOnly = true;
                    options.Cookie.SameSite = SameSiteMode.Lax;
                    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    options.ExpireTimeSpan = TimeSpan.FromDays(180);
                    options.SlidingExpiration = true;
                    // An API answers 401/403 rather than redirecting to a login page.
                    options.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
                    options.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
                    // A session lasts only as long as the passkey that started it, so removing a
                    // lost phone's passkey signs that phone out. Demo sessions have no passkey and
                    // expire on their own; development sign-ins have none and only work in Development.
                    options.Events.OnValidatePrincipal = ctx =>
                    {
                        var principal = ctx.Principal;
                        bool valid;
                        if (principal is null)
                            valid = false;
                        else if (principal.IsDemo())
                            valid = true;
                        else if (principal.PasskeyId() is { } passkeyId)
                            valid = ctx.HttpContext.RequestServices.GetRequiredService<UserService>().PasskeyExists(passkeyId);
                        else
                            valid = ctx.HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();

                        if (!valid)
                            ctx.RejectPrincipal();
                        return Task.CompletedTask;
                    };
                });

            // Passkeys are bound to a domain (the relying party id) and the page origins allowed
            // to use them. Defaults suit local development; production sets its own in
            // appsettings.Production.json. Changing the RP id orphans every enrolled passkey.
            builder.Services.AddFido2(options =>
            {
                options.RPID = builder.Configuration["Passkeys:RelyingPartyId"] ?? "localhost";
                options.RPName = "Knowledge Center";
                options.Origins = (builder.Configuration.GetSection("Passkeys:Origins").Get<string[]>()
                    ?? ["http://localhost:5173"]).ToHashSet();
            });
            builder.Services.AddMemoryCache();

            /* =======================================================
             * CONTROLLERS & JSON OPTIONS
             * ======================================================= */
            builder.Services.AddControllers()
                .AddJsonOptions(options =>
                {
                    options.JsonSerializerOptions.PropertyNamingPolicy = null;
                });

            /* =======================================================
             * SWAGGER / OPENAPI
             * ======================================================= */
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("v1", new OpenApiInfo
                {
                    Title = "Knowledge Center API",
                    Version = "v1"
                });

                // Base URL for reverse proxy
                options.AddServer(new OpenApiServer { Url = "/kc" });

                // Enable XML comments
                var xmlFile = $"{System.Reflection.Assembly.GetExecutingAssembly().GetName().Name}.xml";
                var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
                options.IncludeXmlComments(xmlPath);
            });

            /* =======================================================
             * BUILD THE APP
             * ======================================================= */
            var app = builder.Build();

            // Must run before anything that reads the connection/scheme (rate limiting, HTTPS redirection, etc.)
            app.UseForwardedHeaders();

            // Base Path for API (reverse proxy scenario)
            app.UsePathBase("/kc");
            app.Use((context, next) =>
            {
                context.Request.PathBase = "/kc";
                return next();
            });
            app.UseStaticFiles();

            // Serve uploaded images at /kc/uploads/{fileName} directly from disk —
            // keeps the API out of the hot path for repeat image loads, no NFS
            // mount needed since nginx already proxies all of /kc/* to this app.
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(uploadDirectory),
                RequestPath = "/uploads"
            });

            /* =======================================================
             * SWAGGER UI
             * ======================================================= */
            app.UseSwagger();
            app.UseSwaggerUI(c =>
            {
                c.SwaggerEndpoint("/kc/swagger/v1/swagger.json", "Knowledge Center API v1");
                c.RoutePrefix = "swagger"; // Access at /kc/swagger
                // Lets "Try it out" pass the CSRF guard below and carry the session cookie.
                c.UseRequestInterceptor("(req) => { req.headers['X-KC'] = '1'; req.credentials = 'include'; return req; }");
            });

            /* =======================================================
             * MIDDLEWARE PIPELINE
             * ======================================================= */
            app.UseHttpsRedirection();
            app.UseCors(KCFrontendCors);

            // CSRF guard: the session is a cookie, so a write must also carry X-KC, which a
            // plain form or link can't send and a cross-origin script can't add without
            // passing CORS. The web client sends it on every call.
            app.Use(async (http, next) =>
            {
                if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method)
                    && !HttpMethods.IsOptions(http.Request.Method) && !http.Request.Headers.ContainsKey("X-KC"))
                {
                    http.Response.StatusCode = 400;
                    await http.Response.WriteAsJsonAsync(new { message = "Missing the X-KC header." });
                    return;
                }
                await next(http);
            });

            app.UseAuthentication();
            app.UseAuthorization();

            /* =======================================================
             * ENDPOINT MAPPING
             * ======================================================= */
            app.MapControllers();

            app.Run();
        }

        /// <summary>
        /// The setup-code command: prints a one-time code for enrolling a passkey. With no
        /// username it uses the only user (creating "matt" if there are none).
        /// </summary>
        private static int PrintSetupCode(IConfiguration configuration, string? username)
        {
            var users = new UserService(new DataAccess.Database(configuration.GetConnectionString("DefaultConnection")));

            Models.Auth.User? user;
            if (username is not null)
            {
                user = users.GetUserByUsername(username);
            }
            else
            {
                var all = users.GetAllUsers();
                if (all.Count > 1)
                {
                    Console.Error.WriteLine("There's more than one user; name one: setup-code <username>");
                    Console.Error.WriteLine("Users: " + string.Join(", ", all.Select(u => u.Username)));
                    return 1;
                }
                user = all.FirstOrDefault();
                username = "matt";
            }

            if (user is null)
            {
                user = users.CreateUser(username);
                Console.WriteLine($"Created user {user.Username} (id {user.Id}).");
            }

            var code = users.IssueSetupCode(user.Id);
            Console.WriteLine($"Setup code for {user.Username}: {code}  (one use, expires in {UserService.SetupCodeLifetime.TotalHours:0} hours)");
            return 0;
        }
    }
}

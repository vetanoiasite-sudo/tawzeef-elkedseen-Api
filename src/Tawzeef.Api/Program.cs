using Tawzeef.Api.Email;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Tawzeef.Api.Authentication;
using Tawzeef.Api.Authorization;
using Tawzeef.Api.Middleware;
using Tawzeef.Application.DependencyInjection;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Identity;
using Tawzeef.Infrastructure.DependencyInjection;

// Set DataDirectory to %USERPROFILE% so that LocalDB AttachDBFilename=|DataDirectory|\Tawzeef.Dev.mdf
// resolves to the same location on every developer machine (mirrors the LocalDB default path).
// Must run before the CLI branches below too — they build their own tiny host that reads the same
// connection string, and without this they'd resolve |DataDirectory| to the build output folder
// instead of the real database, failing to attach a .mdf that doesn't exist there.
AppDomain.CurrentDomain.SetData("DataDirectory", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

// One-time operator bootstrap — never an HTTP endpoint, never auto-seeded (BACKEND_GUIDELINES.md
// §14: no placeholder credential is ever created automatically).
// Usage: ASPNETCORE_ENVIRONMENT=Development dotnet run -- seed-superadmin <phone> <password> <full name>
if (args.Length > 0 && args[0] == "seed-superadmin")
{
    await SeedSuperAdminAsync(args);
    return;
}

// Dev/ops support tool — there's no self-service "forgot password" flow yet (no email/SMS
// provider wired up), so this is how a locked-out account gets back in for now.
// Usage: ASPNETCORE_ENVIRONMENT=Development dotnet run -- reset-password <email-or-phone> <newPassword>
if (args.Length > 0 && args[0] == "reset-password")
{
    await ResetPasswordAsync(args);
    return;
}

var builder = WebApplication.CreateBuilder(args);

// 1. Configuration guards — fail fast (BACKEND_GUIDELINES.md §14).
var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey))
    throw new InvalidOperationException("Jwt:Key is not configured. Set JWT__Key (env var) or use user-secrets.");
if (jwtKey.Contains("ChangeMe", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Jwt:Key is a placeholder — supply a real key via the environment.");
if (Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException("Jwt:Key is too short; HMAC-SHA256 needs 32+ bytes.");

var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
if (corsOrigins.Length == 0 && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("Cors:AllowedOrigins is empty outside Development.");

// 2 & 3. Infrastructure + Application.
builder.Services.AddInfrastructure(builder.Configuration);
// 2026-12-08: emails go out after the response, not during it (Email/DeferredEmail.cs).
builder.Services.AddDeferredEmail();
builder.Services.AddApplication();
// 2026-12-16: reading CVs through OCR.space (Ocr:ApiKey in appsettings).
builder.Services.AddHttpClient<Tawzeef.Application.Features.CvReading.ICvTextReader, Tawzeef.Api.Ocr.OcrSpaceTextReader>(c => c.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, Tawzeef.Api.Common.CurrentUser>();

// 4. Authentication (JWT) → authorization (default-deny fallback policy).
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async ctx =>
            {
                var users = ctx.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
                var db = ctx.HttpContext.RequestServices.GetRequiredService<Tawzeef.Infrastructure.Persistence.AppDbContext>();
                if (await ActiveAccountTokenCheck.ValidateAsync(ctx.Principal, users,
                        officeId => db.EmploymentOffices.AnyAsync(o => o.Id == officeId && o.Status == Tawzeef.Domain.Enums.OfficeStatus.Active))
                    != AccountTokenOutcome.Active)
                    ctx.Fail("The account this token belongs to is no longer active.");
            },
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

// 5. CORS — explicit allowlist.
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod()
        .WithExposedHeaders("X-Pagination", "Content-Disposition"));
});

// Confirmed 2026-12-03: the anonymous POST /api/auth/check-availability answers "is this national
// ID / mobile / email already registered?", so without a cap anyone could enumerate who is
// registered. A per-client-IP fixed window keeps it usable for real sign-ups (one registration
// uses 2 checks; an office helping several people from one machine stays well under the cap).
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json";
        await ctx.HttpContext.Response.WriteAsJsonAsync(new
        {
            isSuccess = false,
            errorMessages = new[] { "محاولات كتير في وقت قصير — استنى شوية وجرّب تاني." },
        }, ct);
    };
    void AddPerIpPolicy(string name, int permitLimit) =>
        options.AddPolicy(name, httpContext =>
            System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromMinutes(10),
                    QueueLimit = 0,
                }));

    AddPerIpPolicy(Tawzeef.Api.Common.RateLimitPolicies.RegistrationAvailability, 30);
    AddPerIpPolicy(Tawzeef.Api.Common.RateLimitPolicies.AuthAttempts, 20);
    AddPerIpPolicy(Tawzeef.Api.Common.RateLimitPolicies.OtpSend, 10);
    AddPerIpPolicy(Tawzeef.Api.Common.RateLimitPolicies.CvReading, 10);
});

// Behind a local reverse proxy/tunnel the socket peer is the proxy, not the user — read the real
// client IP from X-Forwarded-For. Only loopback proxies are trusted (ForwardedHeadersOptions'
// default KnownProxies), so a remote caller can't spoof its IP to dodge the limit above.
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
    o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
        | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto);

// 6. Controllers + global permission filter, Swagger.
builder.Services.AddControllers(o => o.Filters.Add<PermissionAuthorizationFilter>())
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new Tawzeef.Api.Common.StrictStringEnumConverterFactory()))
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = ctx =>
    {
        var errors = ctx.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToArray();
        return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(
            Tawzeef.Application.Common.ServiceResult.Invalid(errors));
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// 7. Run IDbInitializer in a scope.
using (var scope = app.Services.CreateScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<IDbInitializer>();
    await initializer.InitializeAsync();
}

// 8. Assert every endpoint is classified — refuse to boot otherwise.
PermissionEndpointAudit.AssertEveryEndpointIsClassified(app.Services);

app.UseForwardedHeaders(); // first, so everything after sees the real client IP
app.UseCors();
app.UseGlobalErrorHandling(); // before auth, so auth failures are shaped too
app.UseMiddleware<Tawzeef.Api.Email.EmailOutboxMiddleware>(); // inside the error handler: a failed request sends no email

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Serve the built React SPA from wwwroot (frontend's `npm run build` writes there directly —
// see frontend/vite.config.ts). Harmless no-op if wwwroot is empty (e.g. API-only dev workflow
// with the separate Vite dev server on :5173).
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

// 2026-12-06: an /api path with no endpoint (a typo, a removed endpoint like the old banners) used
// to fall through to the SPA fallback below and come back as index.html with 200 — the frontend
// then failed parsing HTML as JSON. Real 404, same error envelope as every other API error.
app.MapFallback("/api/{**path}", () => Results.Json(
    new { isSuccess = false, errorMessages = new[] { "الرابط ده مش موجود." } },
    statusCode: StatusCodes.Status404NotFound)).AllowAnonymous();

// Client-side routing fallback: any request that isn't an API route or a real static file
// (e.g. a deep link like /jobs/123 hit directly) gets index.html so React Router can take over.
// AllowAnonymous: the global fallback policy requires auth by default, but the SPA shell itself
// must load before anyone is logged in.
app.MapFallbackToFile("index.html").AllowAnonymous();

app.Run();

static async Task SeedSuperAdminAsync(string[] cliArgs)
{
    if (cliArgs.Length < 5)
    {
        Console.WriteLine("Usage: seed-superadmin <phoneNumber> <email> <password> <fullName...>");
        return;
    }

    var phoneNumber = cliArgs[1];
    var email = cliArgs[2];
    var password = cliArgs[3];
    var fullName = string.Join(' ', cliArgs.Skip(4));

    // Host.CreateApplicationBuilder reads DOTNET_ENVIRONMENT, not ASPNETCORE_ENVIRONMENT — accept
    // either, so "ASPNETCORE_ENVIRONMENT=Development" (what the rest of this app's docs say) works.
    var environmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
        ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
        ?? "Production";
    var hostBuilder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = environmentName });
    hostBuilder.Services.AddInfrastructure(hostBuilder.Configuration);
    hostBuilder.Services.AddScoped<ICurrentUser, Tawzeef.Api.Common.SystemCurrentUser>(); // the audit interceptor needs one — BACKEND_GUIDELINES.md §13
    using var host = hostBuilder.Build();
    using var scope = host.Services.CreateScope();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    if (await userManager.FindByNameAsync(phoneNumber) is not null)
    {
        Console.WriteLine("A user with that phone number already exists.");
        return;
    }

    var user = new ApplicationUser
    {
        Id = Guid.NewGuid(),
        UserName = phoneNumber,
        PhoneNumber = phoneNumber,
        PhoneNumberConfirmed = true,
        Email = email,
        FullName = fullName,
        IsSuperAdmin = true,
    };

    var result = await userManager.CreateAsync(user, password);
    Console.WriteLine(result.Succeeded
        ? $"SuperAdmin created: {user.Id}"
        : string.Join("; ", result.Errors.Select(e => e.Description)));
}

static async Task ResetPasswordAsync(string[] cliArgs)
{
    if (cliArgs.Length < 3)
    {
        Console.WriteLine("Usage: reset-password <email-or-phone> <newPassword>");
        return;
    }

    var identifier = cliArgs[1];
    var newPassword = cliArgs[2];

    var environmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
        ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
        ?? "Production";
    var hostBuilder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = environmentName });
    hostBuilder.Services.AddInfrastructure(hostBuilder.Configuration);
    hostBuilder.Services.AddScoped<ICurrentUser, Tawzeef.Api.Common.SystemCurrentUser>();
    using var host = hostBuilder.Build();
    using var scope = host.Services.CreateScope();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    // Email first (every account created since 2026-11-23 has one), then phone/username (an
    // older account or an office-staff account, which never collects an email) — same lookup
    // order as AuthService.LoginAsync.
    var user = await userManager.FindByEmailAsync(identifier) ?? await userManager.FindByNameAsync(identifier);
    if (user is null)
    {
        Console.WriteLine("No account found with that email or phone number.");
        return;
    }

    // Not GeneratePasswordResetTokenAsync/ResetPasswordAsync — those need a registered
    // IUserTwoFactorTokenProvider, which AddIdentityCore doesn't wire up by default (unlike the
    // full AddIdentity). RemovePasswordAsync + AddPasswordAsync needs no token provider.
    // Check the new password first: RemovePasswordAsync saves straight away, so a refused new
    // password would otherwise leave the account with no password at all.
    foreach (var validator in userManager.PasswordValidators)
    {
        var check = await validator.ValidateAsync(userManager, user, newPassword);
        if (!check.Succeeded)
        {
            Console.WriteLine(string.Join("; ", check.Errors.Select(e => e.Description)));
            return;
        }
    }

    var removeResult = await userManager.RemovePasswordAsync(user);
    if (!removeResult.Succeeded)
    {
        Console.WriteLine(string.Join("; ", removeResult.Errors.Select(e => e.Description)));
        return;
    }

    var result = await userManager.AddPasswordAsync(user, newPassword);
    Console.WriteLine(result.Succeeded
        ? $"Password reset for {user.Email ?? user.PhoneNumber} ({user.FullName})."
        : string.Join("; ", result.Errors.Select(e => e.Description)));
}

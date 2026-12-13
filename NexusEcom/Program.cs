using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using NexusEcom.Components;
using NexusEcom.Controllers.Services;
using NexusEcom.Controllers.Services.Interfaces;
using NexusEcom.Data.Context;
using NexusEcom.Data.Mappings;
using NexusEcom.Data.Repositories;
using NexusEcom.Data.Repositories.Interfaces;
using NexusEcom.DataAccess.Repositories.Interfaces;
using NexusEcom.Utils;
using Solutaris.InfoWARE.ProtectedBrowserStorage.Services;

var builder = WebApplication.CreateBuilder(args);

// Secrets in production are mounted as files (Docker secrets), one file per key, e.g.
// /run/secrets/ConnectionStrings__EssDb. They never appear in environment variables or 'docker inspect'.
builder.Configuration.AddKeyPerFile(
    builder.Configuration["SecretsPath"] ?? "/run/secrets", optional: true, reloadOnChange: false);

builder.AddServiceDefaults();

builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;                  // don't advertise the server software
    k.Limits.MaxRequestBodySize = 1 * 1024 * 1024; // the API only takes small JSON bodies
});

// ---------- Database ----------
// PostgreSQL whenever a connection string is configured. Without one, Development and tests fall back to an
// in-memory database with demo data; any other environment refuses to start rather than silently losing data.
var connectionString = builder.Configuration.GetConnectionString("EssDb");
var useInMemory = string.IsNullOrWhiteSpace(connectionString);
if (useInMemory && !(builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")))
    throw new InvalidOperationException("ConnectionStrings:EssDb is required outside Development.");

builder.Services.AddDbContext<AppDbContext>(options =>
{
    if (useInMemory) options.UseInMemoryDatabase("EssDevelopment");
    else options.UseNpgsql(connectionString, npg => npg.EnableRetryOnFailure(3));
});
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");

DefaultConfigs.Initialize(builder.Configuration);

builder.Services.AddScoped<IIWLocalStorageService, LocalStorageUtil>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<ILeaveRepository, LeaveRepository>();
builder.Services.AddScoped<ILeaveService, LeaveService>();
// AutoMapper 15 signature: (config action, profile marker types). LicenseKey is optional (commercial licence).
builder.Services.AddAutoMapper(cfg =>
{
    var licenseKey = builder.Configuration["AutoMapper:LicenseKey"];
    if (!string.IsNullOrWhiteSpace(licenseKey)) cfg.LicenseKey = licenseKey;
}, typeof(MappingProfile));

builder.Services.AddRazorComponents();
builder.Services.AddControllers();
builder.Services.AddProblemDetails();

// Antiforgery and other protected payloads use Data Protection keys. In a container they must live on a
// volume, otherwise every restart invalidates them.
var keysPath = builder.Configuration["DataProtection:KeysPath"];
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("ess-portal");
if (!string.IsNullOrWhiteSpace(keysPath))
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(c => c.SwaggerDoc("v1", new OpenApiInfo { Title = "NexusEcom API", Version = "v1" }));
}

// ---------- Reverse proxy ----------
// Behind Caddy, the client's real IP and scheme arrive in X-Forwarded-* headers. Only the proxy's network
// is trusted to set them; without this every visitor looks like the proxy and shares one rate-limit bucket.
var behindProxy = builder.Configuration.GetValue<bool>("ReverseProxy:Enabled");
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    foreach (var cidr in builder.Configuration.GetSection("ReverseProxy:KnownNetworks").Get<string[]>() ?? [])
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
});

// ---------- Authentication ----------
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["JwtSettings:Issuer"],
            ValidAudience = builder.Configuration["JwtSettings:Audience"],
            // Same validated key the tokens are signed with (throws at startup if missing/weak).
            IssuerSigningKey = DefaultConfigs.GetSigningKey(builder.Configuration),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = DefaultConfigs.CLAIM_EMPLOYEE_NUMBER,
            RoleClaimType = System.Security.Claims.ClaimTypes.Role
        };
        options.Events = new JwtBearerEvents
        {
            // A valid signature isn't enough: the user must still exist, still have the role in the token,
            // and the token must be newer than their last password or role change.
            OnTokenValidated = async ctx =>
            {
                var employeeNo = ctx.Principal?.FindFirst(DefaultConfigs.CLAIM_EMPLOYEE_NUMBER)?.Value;
                var role = ctx.Principal?.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
                var users = ctx.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                if (employeeNo == null || role == null
                    || !await users.IsTokenStillValidAsync(employeeNo, role, ctx.SecurityToken.ValidFrom))
                {
                    ctx.Fail("Token has been revoked.");
                }
            }
        };
    });
builder.Services.AddAuthorization();

// ---------- Rate limiting ----------
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    static string ClientIp(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    // Login, register and password change: 10 per minute per client IP (configurable for tests).
    var authPermits = builder.Configuration.GetValue("RateLimiting:AuthPermitsPerMinute", 10);
    options.AddPolicy(DefaultConfigs.AUTH_RATE_LIMIT_POLICY, ctx =>
        RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = authPermits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));

    // Everything else: a generous ceiling per IP (an office behind one NAT address shares it).
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 1200,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

var app = builder.Build();

// ---------- Database setup ----------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (useInMemory)
    {
        db.Database.EnsureCreated();
    }
    else if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
    {
        // Single-instance deployment: applying migrations at startup is the simplest safe option.
        await db.Database.MigrateAsync();
    }

    // The built-in admin gets its password from configuration the first time only; later restarts never
    // overwrite a password the admin has changed.
    var adminPassword = app.Configuration["Bootstrap:AdminPassword"];
    if (!string.IsNullOrWhiteSpace(adminPassword))
    {
        if (adminPassword.Length < 16)
            throw new InvalidOperationException("Bootstrap:AdminPassword must be at least 16 characters.");
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        await users.EnsureBootstrapAdminAsync(
            DefaultConfigs.BOOTSTRAP_ADMIN_EMPLOYEE_NUMBER,
            app.Configuration["Bootstrap:AdminEmail"] ?? "admin@localhost",
            adminPassword);
    }

    if (useInMemory) DevDataSeeder.Seed(db);
}

// ---------- Pipeline ----------
if (behindProxy) app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "NexusEcom API v1"));
}
else
{
    // API callers get a JSON problem response; browser pages get the Blazor error page. Neither shows details.
    app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/DataTransfer") || ctx.Request.Path.StartsWithSegments("/LeaveApplication"),
        api => api.UseExceptionHandler());
    app.UseWhen(ctx => !(ctx.Request.Path.StartsWithSegments("/DataTransfer") || ctx.Request.Path.StartsWithSegments("/LeaveApplication")),
        web => web.UseExceptionHandler("/Error", createScopeForErrors: true));

    // Behind Caddy, TLS and HSTS are handled at the proxy (and health probes arrive over plain HTTP).
    if (!behindProxy) app.UseHsts();
}

if (!behindProxy) app.UseHttpsRedirection();

app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapDefaultEndpoints();
app.MapControllers();
app.MapRazorComponents<App>();

app.Run();

// Lets the integration tests start the app with WebApplicationFactory<Program>.
public partial class Program;

using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using ModelContextProtocol.AspNetCore;
using Ligare.Core.Options;
using Ligare.Data.Sqlite;
using Ligare.Data.SqlServer;
using Ligare.Data.Postgres;
using Ligare.Web.Endpoints;
using Ligare.Web.Hubs;
using Ligare.Web.Mcp;
using Ligare.Web.Security;
using Ligare.Core.Bridge;
using Ligare.Core.Data;
using Ligare.Core.Mcp;
using Ligare.Core.Services;

var builder = WebApplication.CreateBuilder(args);

// Options
builder.Services.Configure<DeploymentOptions>(builder.Configuration.GetSection(DeploymentOptions.SectionName));
builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection(DatabaseOptions.SectionName));
builder.Services.Configure<AttachmentOptions>(builder.Configuration.GetSection(AttachmentOptions.SectionName));
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.SectionName));

var authOptions = builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();

// Multi-tenant user context
builder.Services.AddScoped<HttpCurrentUserContext>();
builder.Services.AddScoped<ICurrentUserContext>(sp => sp.GetRequiredService<HttpCurrentUserContext>());

// EF Core Multi-Provider (SQLite, SQL Server, or PostgreSQL) — resolved lazily from IOptions so overrides apply cleanly
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
{
    var dbOpts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DatabaseOptions>>().Value;
    if (dbOpts.IsSqlServer)
    {
        options.UseLigareSqlServer(dbOpts.ConnectionString);
    }
    else if (dbOpts.IsPostgres)
    {
        options.UseLigarePostgres(dbOpts.ConnectionString);
    }
    else
    {
        options.UseLigareSqlite(dbOpts.ConnectionString);
    }
});

// ASP.NET Core Identity
builder.Services
    .AddIdentity<AppUser, IdentityRole<Guid>>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireLowercase = false;
        options.Lockout.MaxFailedAccessAttempts = 10;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "ligare_auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.LoginPath = "/login.html";
    options.Events = new CookieAuthenticationEvents
    {
        OnRedirectToLogin = ctx =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api")
                || ctx.Request.Path.StartsWithSegments("/mcp")
                || ctx.Request.Path.StartsWithSegments("/hubs"))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }

            ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        },
        OnRedirectToAccessDenied = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
    };
});

// Authentication schemes: Smart PolicyScheme routing Bearer PAT vs Identity Cookie + optional Google / Entra ID
const string smartAuthScheme = "OkfSmartAuth";
var authBuilder = builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = smartAuthScheme;
        options.DefaultChallengeScheme = smartAuthScheme;
    })
    .AddPolicyScheme(smartAuthScheme, "Cookie or Bearer PAT", options =>
    {
        options.ForwardDefaultSelector = context =>
        {
            var authHeader = context.Request.Headers.Authorization.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(authHeader)
                && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return PatAuthenticationHandler.SchemeName;
            }

            return IdentityConstants.ApplicationScheme;
        };
    })
    .AddScheme<AuthenticationSchemeOptions, PatAuthenticationHandler>(PatAuthenticationHandler.SchemeName, _ => { });

if (authOptions.Google.IsConfigured)
{
    authBuilder.AddGoogle(AuthEndpoints.GoogleScheme, options =>
    {
        options.SignInScheme = IdentityConstants.ExternalScheme;
        options.ClientId = authOptions.Google.ClientId;
        options.ClientSecret = authOptions.Google.ClientSecret;
    });
}

if (authOptions.EntraId.IsConfigured)
{
    authBuilder.AddOpenIdConnect(AuthEndpoints.EntraIdScheme, options =>
    {
        options.SignInScheme = IdentityConstants.ExternalScheme;
        options.Authority = $"https://login.microsoftonline.com/{authOptions.EntraId.TenantId}/v2.0";
        options.ClientId = authOptions.EntraId.ClientId;
        options.ClientSecret = authOptions.EntraId.ClientSecret;
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.SaveTokens = false;
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.Scope.Add("email");
    });
}

builder.Services.AddAuthorization(options =>
{
    options.DefaultPolicy = new AuthorizationPolicyBuilder(
            IdentityConstants.ApplicationScheme,
            PatAuthenticationHandler.SchemeName)
        .RequireAuthenticatedUser()
        .Build();
});

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "ligare_csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
});

// Rate limiting
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("auth", limiter =>
    {
        limiter.PermitLimit = 30;
        limiter.Window = TimeSpan.FromMinutes(1);
    });
    options.AddFixedWindowLimiter("uploads", limiter =>
    {
        limiter.PermitLimit = 60;
        limiter.Window = TimeSpan.FromMinutes(1);
    });
    options.AddFixedWindowLimiter("mcp", limiter =>
    {
        limiter.PermitLimit = 120;
        limiter.Window = TimeSpan.FromMinutes(1);
    });
});

// Health checks
builder.Services.AddHealthChecks();

// SignalR
builder.Services.AddSignalR();
builder.Services.AddSingleton<IWorkspaceChangeNotifier, SignalRWorkspaceChangeNotifier>();

// Core Ligare services (scoped so every service shares the request's AppDbContext & ICurrentUserContext)
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<HtmlSanitizerService>();
builder.Services.AddSingleton<IAttachmentStorage, ConfigurableAttachmentStorage>();
builder.Services.AddSingleton<WebUnsupportedPicker>();
builder.Services.AddSingleton<IBackupDestinationPicker>(sp => sp.GetRequiredService<WebUnsupportedPicker>());
builder.Services.AddSingleton<ITaskMarkdownExportDestinationPicker>(sp => sp.GetRequiredService<WebUnsupportedPicker>());
builder.Services.AddSingleton<IDatabaseRestoreSourcePicker>(sp => sp.GetRequiredService<WebUnsupportedPicker>());
builder.Services.AddSingleton<IAutomaticBackupDirectoryPicker>(sp => sp.GetRequiredService<WebUnsupportedPicker>());
builder.Services.AddSingleton<ApplicationLifetimeService>();

builder.Services.AddScoped<IAppPreferencePathProvider, WebPreferencePathProvider>();
builder.Services.AddScoped<AppPreferenceService>();
builder.Services.AddScoped<LookupSeedService>();
builder.Services.AddScoped<WorkspaceService>();
builder.Services.AddScoped<ApiTokenService>();
builder.Services.AddScoped<IssueService>();
builder.Services.AddScoped<ImageService>();
builder.Services.AddScoped<TaskLifecycleService>();
builder.Services.AddScoped<TaskListService>();
builder.Services.AddScoped<TaskService>();
builder.Services.AddScoped<TaskChecklistService>();
builder.Services.AddScoped<TaskRelationService>();
builder.Services.AddScoped<TaskAttachmentService>();
builder.Services.AddScoped<TaskMarkdownExportService>();
builder.Services.AddScoped<SampleDataSeeder>();
builder.Services.AddScoped<SampleDataService>();
builder.Services.AddScoped<DatabaseBackupService>();
builder.Services.AddScoped<AutomaticBackupService>();
builder.Services.AddScoped<DatabaseMaintenanceService>();
builder.Services.AddSingleton<IExternalLinkLauncher, WebNoOpExternalLinkLauncher>();
builder.Services.AddScoped<ExternalLinkService>();
builder.Services.AddSingleton(sp =>
{
    var env = sp.GetRequiredService<IWebHostEnvironment>();
    return new McpClientConfigurationService(env.ContentRootPath);
});
builder.Services.AddScoped(sp =>
{
    var env = sp.GetRequiredService<IWebHostEnvironment>();
    var mcp = sp.GetRequiredService<McpClientConfigurationService>();
    return new HelpRuntimeContextService(env.ContentRootPath, Path.Combine(env.ContentRootPath, "data", "ligare.db"), mcp);
});
builder.Services.AddScoped<ApplicationCommandService>();
builder.Services.AddScoped<BridgeMessageHandler>();

// Remote MCP Server over Streamable HTTP (/mcp)
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = "ligare", Version = "2.0.0" };
        options.ServerInstructions = """
            Ligare multi-user MCP server. Every request is authenticated and scoped to your active workspace and role.
            Start with read-only tools (task_get_lookups, task_list_list, task_list, task_get_context) before proposing changes.
            Follow draft -> review -> approve -> write -> verify. Prefer task_patch for partial updates.
            Read the OKF knowledge bundle via MCP Resources (okf://todo/index.md) for schema and lifecycle conventions.
            """;
    })
    // Share the HTTP request scope populated by WorkspaceResolutionMiddleware.
    .WithHttpTransport(options => options.Stateless = true)
    .WithToolsFromAssembly(typeof(TaskTools).Assembly)
    .WithResourcesFromAssembly(typeof(OkfMcpResources).Assembly);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

// Apply pending EF Core migrations & seed global lookups on startup
var startupDbOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<DatabaseOptions>>().Value;
if (startupDbOptions.AutoMigrateOnStartup)
{
    await using var scope = app.Services.CreateAsyncScope();
    var currentUser = scope.ServiceProvider.GetRequiredService<HttpCurrentUserContext>();
    currentUser.BypassTenantFilter = true;

    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await dbContext.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<LookupSeedService>().SeedAsync();
    await scope.ServiceProvider.GetRequiredService<WorkspaceService>().EnsureDefaultListsForAllWorkspacesAsync();
}

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

// Security headers
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; connect-src 'self' ws: wss:;";
    await next();
});

app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<WorkspaceResolutionMiddleware>();
app.UseAuthorization();

app.UseDefaultFiles();
app.UseStaticFiles();

var helpStaticDir = new[]
{
    Path.Combine(AppContext.BaseDirectory, "wwwroot", "help"),
    Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "docs", "help"))
}.FirstOrDefault(Directory.Exists);

if (helpStaticDir is not null)
{
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(helpStaticDir),
        RequestPath = "/help"
    });
}

// Health endpoints
app.MapGet("/health/live", () => Results.Ok(new { status = "live" })).AllowAnonymous();
app.MapGet("/health/ready", async (AppDbContext db, CancellationToken ct) =>
{
    var canConnect = await db.Database.CanConnectAsync(ct);
    return canConnect
        ? Results.Ok(new { status = "ready", provider = db.Database.ProviderName })
        : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

// Application endpoints
app.MapAuthEndpoints();
app.MapBridgeAndFileEndpoints();
app.MapWorkspaceAndTokenEndpoints();
app.MapHub<WorkspaceHub>("/hubs/workspace");
app.MapMcp("/mcp").RequireAuthorization().RequireRateLimiting("mcp");

app.Run();

public partial class Program;

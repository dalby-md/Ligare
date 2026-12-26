using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ligare.Core.Options;
using Ligare.Web.Security;
using Ligare.Core.Data;
using Ligare.Core.Services;

namespace Ligare.Web.Endpoints;

public static class WorkspaceAndTokenEndpoints
{
    internal static void SelectWorkspace(HttpContext httpContext, Guid workspaceId)
    {
        httpContext.Response.Cookies.Append(
            WorkspaceResolutionMiddleware.WorkspaceCookieName,
            workspaceId.ToString(),
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = httpContext.Request.IsHttps,
                Expires = DateTimeOffset.UtcNow.AddDays(30)
            });
    }

    public static void MapWorkspaceAndTokenEndpoints(this WebApplication app)
    {
        var wsGroup = app.MapGroup("/api/workspaces").RequireAuthorization();

        wsGroup.MapGet("/revision", (
            HttpResponse response, ICurrentUserContext user, WorkspaceRevisions revisions) =>
        {
            response.Headers.CacheControl = "no-store";
            return user.WorkspaceId is Guid id
                ? Results.Ok(new { revision = revisions.Get(id) })
                : Results.Forbid();
        });

        wsGroup.MapGet("/", async (HttpCurrentUserContext currentUser, WorkspaceService workspaceService, CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            return Results.Ok(await workspaceService.GetUserWorkspacesAsync(userId, ct));
        });

        wsGroup.MapPost("/", async (
            CreateWorkspaceRequest request,
            HttpCurrentUserContext currentUser,
            WorkspaceService workspaceService,
            IOptions<DeploymentOptions> deployment,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            if (deployment.Value.IsPersonalMode)
            {
                return Results.BadRequest(new { error = "PersonalMode", message = "Shared workspaces are disabled in Personal deployment mode." });
            }

            try
            {
                var created = await workspaceService.CreateSharedWorkspaceAsync(userId, request.Name, ct);
                return Results.Ok(created);
            }
            catch (ValidationException ex)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = ex.Message });
            }
        });

        wsGroup.MapPost("/import", async (
            ImportWorkspaceRequest request,
            HttpCurrentUserContext currentUser,
            WorkspaceImportExportService importExportService,
            IOptions<DeploymentOptions> deployment,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            if (deployment.Value.IsPersonalMode)
            {
                return Results.BadRequest(new { error = "PersonalMode", message = "Shared workspaces are disabled in Personal deployment mode." });
            }

            try
            {
                var result = await importExportService.ImportIntoNewWorkspaceAsync(userId, request.Name, request.Data, ct);
                return Results.Ok(new
                {
                    id = result.Workspace.Id,
                    workspace = result.Workspace,
                    importedLists = result.ImportedLists,
                    importedTasks = result.ImportedTasks,
                    importedRelations = result.ImportedRelations
                });
            }
            catch (ValidationException ex)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = ex.Message });
            }
        });

        wsGroup.MapPost("/import-current", async (
            ImportCurrentWorkspaceRequest request,
            HttpCurrentUserContext currentUser,
            WorkspaceImportExportService importExportService,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid) return Results.Unauthorized();
            if (currentUser.WorkspaceId is not Guid wsId)
            {
                return Results.BadRequest(new { error = "NoWorkspace", message = "No active workspace selected." });
            }
            if (!currentUser.CanWriteWorkspace)
            {
                return Results.Forbid();
            }

            try
            {
                var summary = await importExportService.ImportIntoExistingWorkspaceAsync(wsId, request.Data, ct);
                return Results.Ok(summary);
            }
            catch (ValidationException ex)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = ex.Message });
            }
        });

        wsGroup.MapPost("/{workspaceId:guid}/select", async (
            Guid workspaceId,
            HttpContext httpContext,
            HttpCurrentUserContext currentUser,
            WorkspaceService workspaceService,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            var membership = await workspaceService.GetMembershipAsync(userId, workspaceId, ct);
            if (membership is null)
            {
                return Results.Forbid();
            }

            SelectWorkspace(httpContext, workspaceId);

            return Results.Ok(new { activeWorkspaceId = workspaceId, role = membership.Role });
        });

        wsGroup.MapGet("/{workspaceId:guid}/members", async (
            Guid workspaceId,
            HttpCurrentUserContext currentUser,
            WorkspaceService workspaceService,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            var membership = await workspaceService.GetMembershipAsync(userId, workspaceId, ct);
            if (membership is null) return Results.Forbid();

            return Results.Ok(await workspaceService.GetMembersAsync(workspaceId, ct));
        });

        wsGroup.MapGet("/{workspaceId:guid}/member-candidates", async (
            Guid workspaceId, string? q, HttpContext http, HttpCurrentUserContext currentUser,
            WorkspaceService workspaces, SystemSettingsService settings, AppDbContext db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            var membership = await workspaces.GetMembershipAsync(userId, workspaceId, ct);
            if (currentUser.IsApiTokenAuth || !(await settings.GetAsync(ct)).CanBrowseUsers(currentUser.IsSystemAdmin, membership?.Role))
                return Results.Forbid();

            var term = q?.Trim().ToUpperInvariant() ?? "";
            if (term.Length > 256) return Results.BadRequest();
            var candidates = db.Users.AsNoTracking().Where(u => u.Email != null &&
                !u.WorkspaceMemberships.Any(m => m.WorkspaceId == workspaceId));
            if (term.Length > 0)
                candidates = candidates.Where(u => u.DisplayName.ToUpper().Contains(term) ||
                    (u.NormalizedEmail != null && u.NormalizedEmail.Contains(term)));
            return Results.Ok(await candidates.OrderBy(u => u.DisplayName).ThenBy(u => u.Email)
                .Select(u => new { u.Id, u.DisplayName, u.Email }).Take(20).ToListAsync(ct));
        });

        wsGroup.MapPost("/{workspaceId:guid}/members", async (
            Guid workspaceId, AddMemberRequest request, HttpCurrentUserContext currentUser,
            WorkspaceService workspaces, SystemSettingsService settings, CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            var membership = await workspaces.GetMembershipAsync(userId, workspaceId, ct);
            if (currentUser.IsApiTokenAuth || !(await settings.GetAsync(ct)).CanBrowseUsers(currentUser.IsSystemAdmin, membership?.Role))
                return Results.Forbid();
            try
            {
                await workspaces.AddExistingMemberAsync(workspaceId, request.UserId, request.Role, userId, ct);
                return Results.Ok(new { added = true });
            }
            catch (ValidationException ex)
            {
                return Results.BadRequest(new { message = ex.Message });
            }
        });

        wsGroup.MapPost("/{workspaceId:guid}/invites", async (
            Guid workspaceId,
            AccountMail mail,
            CreateInviteRequest request,
            AppDbContext db,
            SystemSettingsService systemSettings,
            HttpCurrentUserContext currentUser,
            WorkspaceService workspaceService,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            var membership = await workspaceService.GetMembershipAsync(userId, workspaceId, ct);
            if (membership is null || (!WorkspaceRoles.IsOwner(membership.Role) && !currentUser.IsSystemAdmin))
            {
                return Results.Forbid();
            }

            var settings = await systemSettings.GetAsync(ct);
            if (settings.RegistrationMode == RegistrationModes.SingleUser)
                return Results.Forbid();
            if (settings.AdminInvitesOnly && !currentUser.IsSystemAdmin)
            {
                var email = request.Email?.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(email) || !await db.Users.AnyAsync(u => u.NormalizedEmail == email, ct))
                    return Results.Json(new { message = "Only system administrators can invite new users. Ask an administrator to invite this person to Ligare first." },
                        statusCode: StatusCodes.Status403Forbidden);
            }

            try
            {
                var invite = await workspaceService.CreateInviteAsync(
                    workspaceId,
                    request.Email ?? string.Empty,
                    request.Role ?? WorkspaceRoles.Editor,
                    userId,
                    request.DisplayName,
                    request.ExpiresInDays ?? 7,
                    ct);
                return await mail.InvitationAsync(invite, settings.EnableLocalLogin, ct);
            }
            catch (ValidationException ex)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = ex.Message });
            }
        });

        wsGroup.MapPatch("/{workspaceId:guid}/members/{targetUserId:guid}", async (
            Guid workspaceId,
            Guid targetUserId,
            UpdateMemberRoleRequest request,
            HttpCurrentUserContext currentUser,
            WorkspaceService workspaceService,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            var membership = await workspaceService.GetMembershipAsync(userId, workspaceId, ct);
            if (membership is null || (!WorkspaceRoles.IsOwner(membership.Role) && !currentUser.IsSystemAdmin))
            {
                return Results.Forbid();
            }

            try
            {
                await workspaceService.UpdateMemberRoleAsync(workspaceId, targetUserId, request.Role, ct);
                return Results.Ok(new { updated = true });
            }
            catch (ValidationException ex)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = ex.Message });
            }
        });

        wsGroup.MapDelete("/{workspaceId:guid}/members/{targetUserId:guid}", async (
            Guid workspaceId,
            Guid targetUserId,
            HttpCurrentUserContext currentUser,
            WorkspaceService workspaceService,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            var membership = await workspaceService.GetMembershipAsync(userId, workspaceId, ct);
            if (membership is null || (!WorkspaceRoles.IsOwner(membership.Role) && !currentUser.IsSystemAdmin))
            {
                return Results.Forbid();
            }

            try
            {
                await workspaceService.RemoveMemberAsync(workspaceId, targetUserId, ct);
                return Results.Ok(new { removed = true });
            }
            catch (ValidationException ex)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = ex.Message });
            }
        });

        // Personal Access Tokens (PATs) for remote MCP / CLI
        var tokenGroup = app.MapGroup("/api/tokens").RequireAuthorization();

        tokenGroup.MapGet("/", async (HttpCurrentUserContext currentUser, ApiTokenService tokenService, CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            return Results.Ok(await tokenService.ListAsync(userId, ct));
        });

        tokenGroup.MapPost("/", async (
            CreateTokenRequest request,
            HttpCurrentUserContext currentUser,
            ApiTokenService tokenService,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            try
            {
                DateTime? expiresUtc = request.ExpiresInDays is int days and > 0
                    ? DateTime.UtcNow.AddDays(Math.Clamp(days, 1, 365))
                    : null;
                var created = await tokenService.CreateAsync(
                    userId,
                    request.WorkspaceId ?? currentUser.WorkspaceId,
                    request.Name,
                    request.Scopes ?? "read,write",
                    expiresUtc,
                    ct);
                return Results.Ok(created);
            }
            catch (ValidationException ex)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = ex.Message });
            }
        });

        tokenGroup.MapDelete("/{tokenId:guid}", async (
            Guid tokenId,
            HttpCurrentUserContext currentUser,
            ApiTokenService tokenService,
            CancellationToken ct) =>
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            try
            {
                await tokenService.RevokeAsync(userId, tokenId, ct);
                return Results.Ok(new { revoked = true });
            }
            catch (ValidationException ex)
            {
                return Results.NotFound(new { error = "NotFound", message = ex.Message });
            }
        });

        // OKF knowledge layer over HTTP
        app.MapGet("/api/okf/{*path}", async (string? path, IWebHostEnvironment env, CancellationToken ct) =>
        {
            var relPath = string.IsNullOrWhiteSpace(path) ? "index.md" : path.TrimStart('/');
            var root = Path.GetFullPath(Path.Combine(env.ContentRootPath, "okf", "todo-database"));
            if (!Directory.Exists(root))
            {
                root = Path.GetFullPath(Path.Combine(env.ContentRootPath, "..", "docs", "okf", "todo-database"));
            }

            var target = Path.GetFullPath(Path.Combine(root, relPath));
            if (!target.StartsWith(root, StringComparison.Ordinal) || !File.Exists(target))
            {
                return Results.NotFound();
            }

            var content = await File.ReadAllTextAsync(target, ct);
            return Results.Text(content, "text/markdown");
        }).RequireAuthorization();

        // System Admin overview & site-level invites
        var adminGroup = app.MapGroup("/api/admin").RequireAuthorization();

        adminGroup.MapGet("/overview", async (
            HttpCurrentUserContext currentUser,
            AppDbContext dbContext,
            IOptions<DeploymentOptions> deployment,
            IOptions<DatabaseOptions> database,
            IOptions<AuthOptions> auth,
            SystemSettingsService systemSettings,
            CancellationToken ct) =>
        {
            if (!currentUser.IsSystemAdmin) return Results.Forbid();

            var users = await dbContext.Users
                .AsNoTracking()
                .OrderBy(u => u.CreatedUtc)
                .Select(u => new { u.Id, u.Email, u.DisplayName, u.IsSystemAdmin, u.CreatedUtc, u.LastLoginUtc })
                .ToListAsync(ct);
            var workspaceCount = await dbContext.Workspaces.CountAsync(ct);
            var settings = await systemSettings.GetAsync(ct);

            return Results.Ok(new
            {
                deploymentMode = deployment.Value.Mode,
                databaseProvider = database.Value.Provider,
                settings.RegistrationMode,
                settings.LocalRegistrationMode,
                settings.ExternalRegistrationMode,
                googleEnabled = auth.Value.Google.IsConfigured,
                entraIdEnabled = auth.Value.EntraId.IsConfigured,
                userCount = users.Count,
                workspaceCount,
                users
            });
        });

        adminGroup.MapPost("/invites", CreateAccountInviteAsync);
        app.MapPost("/api/invites", CreateAccountInviteAsync).RequireAuthorization();

        static async Task<IResult> CreateAccountInviteAsync(
            HttpContext context,
            SystemSettingsService systemSettings,
            AccountMail mail,
            CreateInviteRequest request,
            HttpCurrentUserContext currentUser,
            WorkspaceService workspaceService,
            CancellationToken ct)
        {
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            var settings = await systemSettings.GetAsync(ct);
            if (settings.RegistrationMode == RegistrationModes.SingleUser
                || (!currentUser.IsSystemAdmin && (settings.AdminInvitesOnly || context.Request.Path.StartsWithSegments("/api/admin"))))
                return Results.Forbid();
            try
            {
                var invite = await workspaceService.CreateInviteAsync(
                    workspaceId: null,
                    request.Email ?? string.Empty,
                    request.Role ?? WorkspaceRoles.Editor,
                    userId,
                    request.DisplayName,
                    request.ExpiresInDays ?? 7,
                    ct);
                return await mail.InvitationAsync(invite, settings.EnableLocalLogin, ct);
            }
            catch (ValidationException ex)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = ex.Message });
            }
        }
    }
}

public sealed record CreateWorkspaceRequest(string Name);
public sealed record ImportWorkspaceRequest(string? Name, WorkspaceExportDocument? Data);
public sealed record ImportCurrentWorkspaceRequest(WorkspaceExportDocument? Data);
public sealed record CreateInviteRequest(string Email, string? Role, int? ExpiresInDays, string? DisplayName = null);
public sealed record AddMemberRequest(Guid UserId, string Role);
public sealed record UpdateMemberRoleRequest(string Role);
public sealed record CreateTokenRequest(string Name, Guid? WorkspaceId, string? Scopes, int? ExpiresInDays, string? DisplayName = null);

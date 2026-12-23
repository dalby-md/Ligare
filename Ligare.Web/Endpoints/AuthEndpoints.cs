using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ligare.Core.Options;
using Ligare.Web.Security;
using Ligare.Core.Data;
using Ligare.Core.Services;

namespace Ligare.Web.Endpoints;

public static class AuthEndpoints
{
    public const string EntraIdScheme = "EntraId";
    public const string GoogleScheme = "Google";
    private const string ShowExternalAuthInfoKey = "showExternalAuthInfo";

    public static void MapAuthEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/auth");

        group.MapGet("/config", async (
            AppDbContext dbContext,
            IOptions<DeploymentOptions> deployment,
            IOptions<DatabaseOptions> database,
            IOptions<AuthOptions> auth,
            CancellationToken ct) =>
        {
            var hasAnyUsers = await dbContext.Users.AnyAsync(ct);
            var effectiveRegMode = deployment.Value.IsPersonalMode
                ? RegistrationModes.SingleUser
                : auth.Value.RegistrationMode;
            var showExternalAuthInfo = await ReadShowExternalAuthInfoAsync(dbContext, ct);

            return Results.Ok(new
            {
                deploymentMode = deployment.Value.Mode,
                isPersonalMode = deployment.Value.IsPersonalMode,
                databaseProvider = database.Value.NormalizedProvider,
                registrationMode = effectiveRegMode,
                hasAnyUsers,
                enableLocalLogin = auth.Value.EnableLocalLogin,
                showExternalAuthInfo,
                googleEnabled = auth.Value.Google.IsConfigured,
                googleMissingCredentials = auth.Value.Google.Enabled && !auth.Value.Google.IsConfigured,
                entraIdEnabled = auth.Value.EntraId.IsConfigured,
                entraIdMissingCredentials = auth.Value.EntraId.Enabled && !auth.Value.EntraId.IsConfigured
            });
        }).AllowAnonymous();

        group.MapPut("/settings", async (
            UpdateAuthSettingsRequest request,
            AppDbContext dbContext,
            ICurrentUserContext currentUser,
            CancellationToken ct) =>
        {
            if (!currentUser.IsAuthenticated || currentUser.UserId is not Guid userId)
            {
                return Results.Unauthorized();
            }

            if (!currentUser.IsSystemAdmin)
            {
                return Results.Forbid();
            }

            var pref = await dbContext.UserPreferences
                .FirstOrDefaultAsync(p => p.UserId == userId, ct);

            JsonObject root;
            if (pref is null)
            {
                root = new JsonObject();
                pref = new UserPreference
                {
                    UserId = userId,
                    PreferencesJson = "{}",
                    UpdatedUtc = DateTime.UtcNow
                };
                dbContext.UserPreferences.Add(pref);
            }
            else
            {
                try
                {
                    root = JsonNode.Parse(pref.PreferencesJson) as JsonObject ?? new JsonObject();
                }
                catch (JsonException)
                {
                    root = new JsonObject();
                }
            }

            root[ShowExternalAuthInfoKey] = request.ShowExternalAuthInfo;
            pref.PreferencesJson = root.ToJsonString();
            pref.UpdatedUtc = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(ct);

            return Results.Ok(new { showExternalAuthInfo = request.ShowExternalAuthInfo });
        }).RequireAuthorization();

        group.MapGet("/me", async (
            HttpContext httpContext,
            ICurrentUserContext currentUser,
            WorkspaceService workspaceService,
            WorkspaceRevisions revisions,
            IAntiforgery antiforgery,
            IOptions<DeploymentOptions> deployment,
            CancellationToken ct) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(httpContext);
            if (!currentUser.IsAuthenticated || currentUser.UserId is not Guid userId)
            {
                return Results.Ok(new
                {
                    authenticated = false,
                    csrfToken = tokens.RequestToken,
                    deploymentMode = deployment.Value.Mode,
                    isPersonalMode = deployment.Value.IsPersonalMode
                });
            }

            var workspaces = await workspaceService.GetUserWorkspacesAsync(userId, ct);
            return Results.Ok(new
            {
                authenticated = true,
                csrfToken = tokens.RequestToken,
                deploymentMode = deployment.Value.Mode,
                isPersonalMode = deployment.Value.IsPersonalMode,
                user = new
                {
                    id = userId,
                    email = currentUser.Email,
                    displayName = currentUser.DisplayName,
                    isSystemAdmin = currentUser.IsSystemAdmin
                },
                activeWorkspaceId = currentUser.WorkspaceId,
                workspaceRevision = currentUser.WorkspaceId is Guid id ? revisions.Get(id) : (Guid?)null,
                activeRole = currentUser.WorkspaceRole,
                workspaces
            });
        }).AllowAnonymous();

        group.MapPost("/register", async (
            RegisterRequest request,
            AppDbContext dbContext,
            UserManager<AppUser> userManager,
            SignInManager<AppUser> signInManager,
            WorkspaceService workspaceService,
            IOptions<DeploymentOptions> deployment,
            IOptions<AuthOptions> auth,
            CancellationToken ct) =>
        {
            if (!auth.Value.EnableLocalLogin)
            {
                return Results.BadRequest(new { error = "LocalDisabled", message = "Local registration is disabled on this server." });
            }

            var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
            var displayName = string.IsNullOrWhiteSpace(request.DisplayName) ? email : request.DisplayName.Trim();
            if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = "A valid email address is required." });
            }

            if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = "Password must be at least 8 characters." });
            }

            var hasAnyUsers = await dbContext.Users.AnyAsync(ct);
            var effectiveRegMode = deployment.Value.IsPersonalMode
                ? RegistrationModes.SingleUser
                : auth.Value.RegistrationMode;

            WorkspaceInvite? validInvite = null;
            if (hasAnyUsers)
            {
                if (string.Equals(effectiveRegMode, RegistrationModes.SingleUser, StringComparison.OrdinalIgnoreCase))
                {
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                }

                if (string.Equals(effectiveRegMode, RegistrationModes.InviteOnly, StringComparison.OrdinalIgnoreCase))
                {
                    validInvite = await workspaceService.FindValidInviteAsync(request.InviteToken, email, ct);
                    if (validInvite is null)
                    {
                        return Results.Json(
                            new { error = "InviteRequired", message = "Registration is invite-only. A valid invitation is required." },
                            statusCode: StatusCodes.Status403Forbidden);
                    }
                }
                else if (!string.IsNullOrWhiteSpace(request.InviteToken))
                {
                    validInvite = await workspaceService.FindValidInviteAsync(request.InviteToken, email, ct);
                }
            }

            var user = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = displayName,
                IsSystemAdmin = !hasAnyUsers,
                CreatedUtc = DateTime.UtcNow,
                LastLoginUtc = DateTime.UtcNow
            };

            var createResult = await userManager.CreateAsync(user, request.Password);
            if (!createResult.Succeeded)
            {
                var firstError = createResult.Errors.FirstOrDefault()?.Description ?? "Could not create account.";
                return Results.BadRequest(new { error = "RegistrationFailed", message = firstError });
            }

            var personalWorkspace = await workspaceService.EnsurePersonalWorkspaceAsync(user, ct);
            if (validInvite is not null)
            {
                await workspaceService.AcceptInviteAsync(validInvite, user, ct);
            }

            await signInManager.SignInAsync(user, isPersistent: true);
            var workspaces = await workspaceService.GetUserWorkspacesAsync(user.Id, ct);

            return Results.Ok(new
            {
                user = new { user.Id, user.Email, user.DisplayName, user.IsSystemAdmin },
                activeWorkspaceId = validInvite?.WorkspaceId ?? personalWorkspace.Id,
                workspaces
            });
        }).AllowAnonymous().RequireRateLimiting("auth");

        group.MapPost("/login", async (
            LoginRequest request,
            UserManager<AppUser> userManager,
            SignInManager<AppUser> signInManager,
            WorkspaceService workspaceService,
            IOptions<AuthOptions> auth,
            CancellationToken ct) =>
        {
            if (!auth.Value.EnableLocalLogin)
            {
                return Results.BadRequest(new { error = "LocalDisabled", message = "Local password sign-in is disabled on this server." });
            }

            var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
            var user = await userManager.FindByEmailAsync(email);
            if (user is null)
            {
                return Results.Unauthorized();
            }

            var result = await signInManager.PasswordSignInAsync(user, request.Password ?? string.Empty, isPersistent: true, lockoutOnFailure: true);
            if (!result.Succeeded)
            {
                return Results.Unauthorized();
            }

            user.LastLoginUtc = DateTime.UtcNow;
            await userManager.UpdateAsync(user);
            var personal = await workspaceService.EnsurePersonalWorkspaceAsync(user, ct);
            var workspaces = await workspaceService.GetUserWorkspacesAsync(user.Id, ct);

            return Results.Ok(new
            {
                user = new { user.Id, user.Email, user.DisplayName, user.IsSystemAdmin },
                activeWorkspaceId = personal.Id,
                workspaces
            });
        }).AllowAnonymous().RequireRateLimiting("auth");

        group.MapPost("/logout", async (
            HttpContext httpContext,
            SignInManager<AppUser> signInManager) =>
        {
            await signInManager.SignOutAsync();
            httpContext.Response.Cookies.Delete(WorkspaceResolutionMiddleware.WorkspaceCookieName);
            return Results.Ok(new { signedOut = true });
        });

        group.MapGet("/external/{provider}", (
            string provider,
            string? inviteToken,
            IOptions<AuthOptions> auth) =>
        {
            var scheme = provider.ToLowerInvariant() switch
            {
                "google" when auth.Value.Google.IsConfigured => GoogleScheme,
                "entraid" or "microsoft" when auth.Value.EntraId.IsConfigured => EntraIdScheme,
                _ => null
            };

            if (scheme is null)
            {
                return Results.BadRequest(new { error = "ProviderNotConfigured", message = $"External provider '{provider}' is not enabled." });
            }

            var properties = new AuthenticationProperties
            {
                RedirectUri = "/api/auth/external-callback"
            };
            if (!string.IsNullOrWhiteSpace(inviteToken))
            {
                properties.Items["inviteToken"] = inviteToken.Trim();
            }

            properties.Items["scheme"] = scheme;
            return Results.Challenge(properties, [scheme]);
        }).AllowAnonymous();

        group.MapGet("/external-callback", async (
            HttpContext httpContext,
            AppDbContext dbContext,
            UserManager<AppUser> userManager,
            SignInManager<AppUser> signInManager,
            WorkspaceService workspaceService,
            IOptions<DeploymentOptions> deployment,
            IOptions<AuthOptions> auth,
            CancellationToken ct) =>
        {
            var authResult = await httpContext.AuthenticateAsync(IdentityConstants.ExternalScheme);
            if (!authResult.Succeeded || authResult.Principal is null)
            {
                return Results.Redirect("/login.html?error=external_failed");
            }

            var scheme = authResult.Properties?.Items.TryGetValue("scheme", out var s) == true && !string.IsNullOrWhiteSpace(s)
                ? s
                : authResult.Ticket?.AuthenticationScheme ?? "External";
            var inviteToken = authResult.Properties?.Items.TryGetValue("inviteToken", out var t) == true ? t : null;

            var providerKey = authResult.Principal.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? authResult.Principal.FindFirstValue("oid")
                ?? authResult.Principal.FindFirstValue("sub");
            var email = (authResult.Principal.FindFirstValue(ClaimTypes.Email)
                ?? authResult.Principal.FindFirstValue("preferred_username"))?.Trim().ToLowerInvariant();
            var displayName = authResult.Principal.FindFirstValue(ClaimTypes.Name) ?? email ?? "User";

            if (string.IsNullOrWhiteSpace(providerKey) || string.IsNullOrWhiteSpace(email))
            {
                await httpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Results.Redirect("/login.html?error=missing_claims");
            }

            var user = await userManager.FindByLoginAsync(scheme, providerKey)
                ?? await userManager.FindByEmailAsync(email);

            if (user is null)
            {
                var hasAnyUsers = await dbContext.Users.AnyAsync(ct);
                var effectiveRegMode = deployment.Value.IsPersonalMode
                    ? RegistrationModes.SingleUser
                    : auth.Value.RegistrationMode;

                var isEntraAutoProvision = string.Equals(scheme, EntraIdScheme, StringComparison.OrdinalIgnoreCase)
                    && auth.Value.EntraId.AutoProvisionTenantUsers
                    && !deployment.Value.IsPersonalMode;

                WorkspaceInvite? validInvite = null;
                if (hasAnyUsers && !isEntraAutoProvision)
                {
                    if (string.Equals(effectiveRegMode, RegistrationModes.SingleUser, StringComparison.OrdinalIgnoreCase))
                    {
                        await httpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                        return Results.Redirect("/login.html?error=registration_closed");
                    }

                    if (string.Equals(effectiveRegMode, RegistrationModes.InviteOnly, StringComparison.OrdinalIgnoreCase))
                    {
                        validInvite = await workspaceService.FindValidInviteAsync(inviteToken, email, ct);
                        if (validInvite is null)
                        {
                            await httpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                            return Results.Redirect("/login.html?error=invite_required");
                        }
                    }
                }
                else if (hasAnyUsers && !string.IsNullOrWhiteSpace(inviteToken))
                {
                    validInvite = await workspaceService.FindValidInviteAsync(inviteToken, email, ct);
                }

                user = new AppUser
                {
                    Id = Guid.NewGuid(),
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    DisplayName = displayName,
                    IsSystemAdmin = !hasAnyUsers,
                    CreatedUtc = DateTime.UtcNow,
                    LastLoginUtc = DateTime.UtcNow
                };

                var createResult = await userManager.CreateAsync(user);
                if (!createResult.Succeeded)
                {
                    await httpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Results.Redirect("/login.html?error=create_failed");
                }

                await userManager.AddLoginAsync(user, new UserLoginInfo(scheme, providerKey, scheme));
                await workspaceService.EnsurePersonalWorkspaceAsync(user, ct);
                if (validInvite is not null)
                {
                    await workspaceService.AcceptInviteAsync(validInvite, user, ct);
                }
            }
            else
            {
                var logins = await userManager.GetLoginsAsync(user);
                if (!logins.Any(l => l.LoginProvider == scheme && l.ProviderKey == providerKey))
                {
                    await userManager.AddLoginAsync(user, new UserLoginInfo(scheme, providerKey, scheme));
                }

                user.LastLoginUtc = DateTime.UtcNow;
                await userManager.UpdateAsync(user);
                await workspaceService.EnsurePersonalWorkspaceAsync(user, ct);
            }

            await httpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            await signInManager.SignInAsync(user, isPersistent: true);
            return Results.Redirect("/");
        }).AllowAnonymous();
    }

    private static async Task<bool> ReadShowExternalAuthInfoAsync(AppDbContext dbContext, CancellationToken ct)
    {
        var adminPrefJson = await dbContext.UserPreferences
            .AsNoTracking()
            .Join(
                dbContext.Users.AsNoTracking().Where(u => u.IsSystemAdmin),
                p => p.UserId,
                u => u.Id,
                (p, _) => new { p.PreferencesJson, p.UpdatedUtc })
            .OrderByDescending(x => x.UpdatedUtc)
            .Select(x => x.PreferencesJson)
            .FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(adminPrefJson))
        {
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(adminPrefJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(ShowExternalAuthInfoKey, out var prop)
                && (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False))
            {
                return prop.GetBoolean();
            }
        }
        catch (JsonException)
        {
            // Fall back to default true if preferences JSON is malformed.
        }

        return true;
    }
}

public sealed record RegisterRequest(string Email, string Password, string? DisplayName, string? InviteToken);
public sealed record LoginRequest(string Email, string Password);
public sealed record UpdateAuthSettingsRequest(bool ShowExternalAuthInfo);

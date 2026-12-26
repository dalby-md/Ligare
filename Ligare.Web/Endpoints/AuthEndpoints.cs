using System.Security.Claims;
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

public static partial class AuthEndpoints
{
    public const string EntraIdScheme = "EntraId";
    public const string GoogleScheme = "Google";

    public static void MapAuthEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/auth");
        MapMailEndpoints(group);

        group.MapGet("/config", async (
            AppDbContext dbContext,
            IOptions<DeploymentOptions> deployment,
            IOptions<DatabaseOptions> database,
            IOptions<DemoOptions> demo,
            SystemSettingsService systemSettings,
            AccountMail mail,
            CancellationToken ct) =>
        {
            var hasAnyUsers = await dbContext.Users.AnyAsync(ct);
            var settings = await systemSettings.GetAsync(ct);

            return Results.Ok(ToConfigResponse(deployment.Value, database.Value, demo.Value, hasAnyUsers, settings, mail.Status));
        }).AllowAnonymous();

        group.MapPut("/profile", async (
            UpdateProfileRequest request, HttpContext http, HttpCurrentUserContext currentUser,
            UserManager<AppUser> users, IAntiforgery antiforgery) =>
        {
            if (currentUser.IsApiTokenAuth) return Results.Forbid();
            if (currentUser.UserId is not Guid userId) return Results.Unauthorized();
            try
            {
                await antiforgery.ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest(new { message = "Refresh the page and try again." });
            }

            var name = request.DisplayName?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 200 || name.Any(char.IsControl))
                return Results.BadRequest(new { message = "Enter a display name of 1 to 200 characters on one line." });

            var user = await users.FindByIdAsync(userId.ToString());
            if (user is null) return Results.Unauthorized();
            user.DisplayName = name;
            user.HasCustomDisplayName = true;
            var result = await users.UpdateAsync(user);
            if (!result.Succeeded)
                return Results.Conflict(new { message = "Could not save your name. Refresh the page and try again." });
            return Results.Ok(new { user.DisplayName });
        }).RequireAuthorization();

        group.MapPut("/settings", async (
            UpdateSystemSettingsRequest request,
            ICurrentUserContext currentUser,
            SystemSettingsService systemSettings,
            AccountMail mail,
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

            try
            {
                var updated = await systemSettings.UpdateAsync(userId, request, ct);
                return Results.Ok(new
                {
                    emailStatus = mail.Status,
                    updated.RegistrationMode,
                    updated.LocalRegistrationMode,
                    updated.ExternalRegistrationMode,
                    updated.DemoMode,
                    updated.InviteOnly,
                    updated.AdminInvitesOnly,
                    updated.AllowOwnerDirectory,
                    enableLocalLogin = updated.EnableLocalLogin,
                    showExternalAuthInfo = updated.ShowExternalAuthInfo,
                    loginBanner = updated.LoginBanner,
                    googleEnabled = updated.DemoMode ? updated.GoogleHasCredentials : updated.GoogleEnabled,
                    googleHasCredentials = updated.GoogleHasCredentials,
                    googleMissingCredentials = updated.GoogleMissingCredentials,
                    entraIdEnabled = !updated.DemoMode && updated.EntraIdEnabled,
                    entraIdHasCredentials = updated.EntraIdHasCredentials,
                    entraIdMissingCredentials = updated.EntraIdMissingCredentials,
                    allowSystemAdminLogEntryDeletion = updated.AllowSystemAdminLogEntryDeletion
                });
            }
            catch (ValidationException ex)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = ex.Message });
            }
        }).RequireAuthorization();

        group.MapGet("/me", async (
            HttpContext httpContext,
            HttpCurrentUserContext currentUser,
            WorkspaceService workspaceService,
            WorkspaceRevisions revisions,
            SystemSettingsService systemSettings,
            IAntiforgery antiforgery,
            SignInManager<AppUser> signInManager,
            IOptions<DeploymentOptions> deployment,
            IOptions<DemoOptions> demo,
            DemoRetentionService demoRetention,
            AccountMail mail,
            CancellationToken ct) =>
        {
            if (demo.Value.IsEnabled)
            {
                await demoRetention.RunSweepAsync(force: false, ct);
            }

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

            if (demo.Value.IsEnabled && await demoRetention.IsUserExpiredAsync(userId, ct))
            {
                await demoRetention.RunSweepAsync(force: true, ct);
                await signInManager.SignOutAsync();
                httpContext.Response.Cookies.Delete(WorkspaceResolutionMiddleware.WorkspaceCookieName);
                return Results.Ok(new
                {
                    authenticated = false,
                    csrfToken = tokens.RequestToken,
                    deploymentMode = deployment.Value.Mode,
                    isPersonalMode = deployment.Value.IsPersonalMode
                });
            }

            var workspaces = await workspaceService.GetUserWorkspacesAsync(userId, ct);
            var settings = await systemSettings.GetAsync(ct);
            var demoStatus = await demoRetention.GetUserDemoStatusAsync(userId, currentUser.WorkspaceId, ct);
            return Results.Ok(new
            {
                authenticated = true,
                emailStatus = settings.EnableLocalLogin ? mail.Status : null,
                canBrowseUsers = !currentUser.IsApiTokenAuth && settings.CanBrowseUsers(currentUser.IsSystemAdmin, currentUser.WorkspaceRole),
                canInviteUsers = settings.RegistrationMode != RegistrationModes.SingleUser
                    && (currentUser.IsSystemAdmin || !settings.AdminInvitesOnly),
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
                workspaces,
                demo = demoStatus
            });
        }).AllowAnonymous();

        group.MapPost("/demo-acknowledge", async (
            DemoAcknowledgeRequest request,
            ICurrentUserContext currentUser,
            DemoRetentionService demoRetention,
            CancellationToken ct) =>
        {
            if (!currentUser.IsAuthenticated || currentUser.UserId is not Guid userId)
            {
                return Results.Unauthorized();
            }

            if (!string.Equals(request.Confirmation?.Trim(), "UNDERSTOOD", StringComparison.Ordinal))
            {
                return Results.BadRequest(new
                {
                    error = "ValidationFailed",
                    message = "Please type UNDERSTOOD to continue."
                });
            }

            await demoRetention.AcknowledgeAsync(userId, ct);
            return Results.Ok(new { acknowledged = true });
        }).RequireAuthorization();

        // Only return the sender's suggestion. Never look up or expose a registered profile here.
        group.MapPost("/invite-name", async (InviteNameRequest request, HttpContext http,
            WorkspaceService workspaces, SystemSettingsService settings, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var policy = await settings.GetAsync(ct);
            var invite = policy.EnableLocalLogin && policy.RegistrationMode != RegistrationModes.SingleUser
                ? await workspaces.FindValidInviteAsync(request.InviteToken, null, ct, policy.AdminInvitesOnly)
                : null;
            return Results.Ok(new { displayName = invite?.DisplayName });
        }).AllowAnonymous().RequireRateLimiting("auth");

        group.MapPost("/register", async (
            RegisterRequest request,
            HttpContext httpContext,
            AppDbContext dbContext,
            UserManager<AppUser> userManager,
            SignInManager<AppUser> signInManager,
            WorkspaceService workspaceService,
            IOptions<DemoOptions> demo,
            DemoRetentionService demoRetention,
            SystemSettingsService systemSettings,
            AccountMail mail,
            CancellationToken ct) =>
        {
            if (demo.Value.IsEnabled)
            {
                await demoRetention.RunSweepAsync(force: false, ct);
            }

            var settings = await systemSettings.GetAsync(ct);
            if (!settings.EnableLocalLogin)
            {
                return Results.BadRequest(new { error = "LocalDisabled", message = "Local registration is disabled on this server." });
            }

            var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
            var proof = mail.ReadProof(request.VerificationToken);
            if (mail.Enabled || request.VerificationToken is not null)
            {
                if (proof is null || (email.Length > 0 && !string.Equals(email, proof.Email, StringComparison.OrdinalIgnoreCase)))
                    return Results.BadRequest(new { message = "Verify your email first. Request another link if it expired." });
                email = proof.Email;
            }
            var displayName = string.IsNullOrWhiteSpace(request.DisplayName) ? null : request.DisplayName.Trim();
            if (displayName is not null && (displayName.Length > 200 || displayName.Any(char.IsControl)))
                return Results.BadRequest(new { message = "Enter a display name of at most 200 characters." });
            if (string.IsNullOrWhiteSpace(request.InviteToken) && (string.IsNullOrWhiteSpace(email) || !email.Contains('@')))
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = "A valid email address is required." });
            }

            if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = "Password must be at least 8 characters." });
            }

            var hasAnyUsers = await dbContext.Users.AnyAsync(ct);
            var (validInvite, rejection) = await CheckRegistrationAsync(hasAnyUsers, request.InviteToken, email,
                settings.LocalRegistrationMode, settings, workspaceService, ct);
            if (rejection == "registration_closed")
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (rejection is not null)
                return Results.Json(new { error = "InviteRequired", message = "Use a valid invitation link for this email address." },
                    statusCode: StatusCodes.Status403Forbidden);

            if (proof is not null && proof.InvitationId != validInvite?.Invitation.Id)
                return Results.BadRequest(new { message = "Use the verification link for this invitation." });

            if (validInvite is not null)
            {
                email = validInvite.Invitation.Email;
                displayName ??= validInvite.DisplayName;
            }

            var user = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                Email = email,
                EmailConfirmed = proof is not null,
                DisplayName = displayName ?? email,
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
                await AcceptAndSelectAsync(httpContext, workspaceService, validInvite, user, ct);
            }

            await signInManager.SignInAsync(user, isPersistent: true);
            var workspaces = await workspaceService.GetUserWorkspacesAsync(user.Id, ct);

            return Results.Ok(new
            {
                user = new { user.Id, user.Email, user.DisplayName, user.IsSystemAdmin },
                activeWorkspaceId = validInvite?.Invitation.WorkspaceId ?? personalWorkspace.Id,
                workspaces
            });
        }).AllowAnonymous().RequireRateLimiting("auth");

        group.MapPost("/login", async (
            LoginRequest request,
            HttpContext httpContext,
            UserManager<AppUser> userManager,
            SignInManager<AppUser> signInManager,
            WorkspaceService workspaceService,
            IOptions<DemoOptions> demo,
            DemoRetentionService demoRetention,
            SystemSettingsService systemSettings,
            CancellationToken ct) =>
        {
            if (demo.Value.IsEnabled)
            {
                await demoRetention.RunSweepAsync(force: false, ct);
            }

            if (!(await systemSettings.GetAsync(ct)).EnableLocalLogin)
            {
                return Results.BadRequest(new { error = "LocalDisabled", message = "Local password sign-in is disabled on this server." });
            }

            var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
            var invite = await workspaceService.FindValidInviteAsync(request.InviteToken, email, ct);
            if (invite is not null)
                email = invite.Invitation.Email;
            if (string.IsNullOrWhiteSpace(email))
                return Results.BadRequest(new { error = "InvalidInvite", message = "Use a valid invitation or sign in without the link." });
            var user = await userManager.FindByEmailAsync(email);
            if (user is null || (demo.Value.IsEnabled && await demoRetention.IsUserExpiredAsync(user.Id, ct)))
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
            if (invite is not null)
                await AcceptAndSelectAsync(httpContext, workspaceService, invite, user, ct);
            var workspaces = await workspaceService.GetUserWorkspacesAsync(user.Id, ct);

            return Results.Ok(new
            {
                user = new { user.Id, user.Email, user.DisplayName, user.IsSystemAdmin },
                activeWorkspaceId = invite?.Invitation.WorkspaceId ?? personal.Id,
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

        group.MapGet("/external/{provider}", async (
            string provider,
            string? inviteToken,
            IOptions<DemoOptions> demo,
            SystemSettingsService systemSettings,
            CancellationToken ct) =>
        {
            if (demo.Value.IsEnabled && !string.Equals(provider, "google", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = "DemoMode", message = "Microsoft Entra ID is unavailable in demo mode." });
            }

            var settings = await systemSettings.GetAsync(ct);
            var googleActive = demo.Value.IsEnabled ? settings.GoogleHasCredentials : settings.GoogleEnabled;
            var scheme = provider.ToLowerInvariant() switch
            {
                "google" when googleActive => GoogleScheme,
                "entraid" or "microsoft" when settings.EntraIdEnabled => EntraIdScheme,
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
            IOptions<DemoOptions> demo,
            DemoRetentionService demoRetention,
            SystemSettingsService systemSettings,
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

            if (demo.Value.IsEnabled)
            {
                await demoRetention.RunSweepAsync(force: false, ct);
                if (!string.Equals(scheme, GoogleScheme, StringComparison.OrdinalIgnoreCase))
                {
                    await httpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Results.Redirect("/login.html?error=demo_google_only");
                }
            }

            var settings = await systemSettings.GetAsync(ct);
            var googleActive = demo.Value.IsEnabled ? settings.GoogleHasCredentials : settings.GoogleEnabled;
            var providerEnabled = string.Equals(scheme, GoogleScheme, StringComparison.OrdinalIgnoreCase)
                ? googleActive
                : string.Equals(scheme, EntraIdScheme, StringComparison.OrdinalIgnoreCase)
                    && settings.EntraIdEnabled;
            if (!providerEnabled)
            {
                await httpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return Results.Redirect("/login.html?error=provider_disabled");
            }

            var providerKey = authResult.Principal.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? authResult.Principal.FindFirstValue("oid")
                ?? authResult.Principal.FindFirstValue("sub");
            var email = (authResult.Principal.FindFirstValue(ClaimTypes.Email)
                ?? authResult.Principal.FindFirstValue("preferred_username"))?.Trim().ToLowerInvariant();
            var providerName = new[]
            {
                authResult.Principal.FindFirstValue("name"),
                authResult.Principal.FindFirstValue(ClaimTypes.Name),
                string.Join(" ", new[]
                {
                    authResult.Principal.FindFirstValue(ClaimTypes.GivenName) ?? authResult.Principal.FindFirstValue("given_name"),
                    authResult.Principal.FindFirstValue(ClaimTypes.Surname) ?? authResult.Principal.FindFirstValue("family_name")
                })
            }.Select(value => value?.Trim()).FirstOrDefault(value =>
                value is { Length: > 0 and <= 200 } && !string.Equals(value, email, StringComparison.OrdinalIgnoreCase));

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
                var (validInvite, rejection) = await CheckRegistrationAsync(hasAnyUsers, inviteToken, email,
                    settings.ExternalRegistrationMode, settings, workspaceService, ct);
                if (rejection is not null)
                {
                    await httpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return Results.Redirect($"/login.html?error={rejection}");
                }

                user = new AppUser
                {
                    Id = Guid.NewGuid(),
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    DisplayName = providerName ?? validInvite?.DisplayName ?? email,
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
                    await AcceptAndSelectAsync(httpContext, workspaceService, validInvite, user, ct);
                }
            }
            else
            {
                var invite = await workspaceService.FindValidInviteAsync(inviteToken, user.Email, ct);
                if (invite is not null)
                    await AcceptAndSelectAsync(httpContext, workspaceService, invite, user, ct);
                var logins = await userManager.GetLoginsAsync(user);
                if (!logins.Any(l => l.LoginProvider == scheme && l.ProviderKey == providerKey))
                {
                    await userManager.AddLoginAsync(user, new UserLoginInfo(scheme, providerKey, scheme));
                }

                if (providerName is not null && !user.HasCustomDisplayName)
                    user.DisplayName = providerName;
                user.LastLoginUtc = DateTime.UtcNow;
                await userManager.UpdateAsync(user);
                await workspaceService.EnsurePersonalWorkspaceAsync(user, ct);
            }

            await httpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            await signInManager.SignInAsync(user, isPersistent: true);
            return Results.Redirect("/");
        }).AllowAnonymous();
    }

    private static async Task<(ValidatedInvite? Invite, string? Rejection)> CheckRegistrationAsync(
        bool hasUsers, string? token, string email, string mode, SystemSettingsSnapshot settings,
        WorkspaceService workspaces, CancellationToken ct)
    {
        // An empty demo must bootstrap through Google, never an uninvited local account.
        if (!hasUsers)
            return (null, string.IsNullOrWhiteSpace(email) || (settings.DemoMode && mode == RegistrationModes.InviteOnly)
                ? "invite_required" : null);
        if (mode == RegistrationModes.SingleUser) return (null, "registration_closed");
        if (mode == RegistrationModes.Open && string.IsNullOrWhiteSpace(token)) return (null, null);

        var invite = await workspaces.FindValidInviteAsync(token, email, ct, settings.AdminInvitesOnly);
        // Only open Google registration can ignore an invalid link in the demo.
        var optional = settings.DemoMode && mode == RegistrationModes.Open;
        return (invite, invite is null && !optional ? "invite_required" : null);
    }

    private static async Task AcceptAndSelectAsync(HttpContext context, WorkspaceService workspaces,
        ValidatedInvite invite, AppUser user, CancellationToken ct)
    {
        await workspaces.AcceptInviteAsync(invite.Invitation, user, ct);
        if (invite.Invitation.WorkspaceId is Guid id)
            WorkspaceAndTokenEndpoints.SelectWorkspace(context, id);
    }

    private static object ToConfigResponse(
        DeploymentOptions deployment,
        DatabaseOptions database,
        DemoOptions demo,
        bool hasAnyUsers,
        SystemSettingsSnapshot settings, string emailStatus) => new
    {
        emailStatus,
        deploymentMode = deployment.Mode,
        isPersonalMode = deployment.IsPersonalMode,
        databaseProvider = database.NormalizedProvider,
        settings.RegistrationMode,
        settings.LocalRegistrationMode,
        settings.ExternalRegistrationMode,
        settings.InviteOnly,
        settings.AdminInvitesOnly,
        settings.AllowOwnerDirectory,
        hasAnyUsers,
        demoMode = demo.IsEnabled,
        demoRetentionDays = demo.UserRetentionDays,
        enableLocalLogin = settings.EnableLocalLogin,
        showExternalAuthInfo = settings.ShowExternalAuthInfo,
        loginBanner = settings.LoginBanner,
        googleEnabled = demo.IsEnabled ? settings.GoogleHasCredentials : settings.GoogleEnabled,
        googleHasCredentials = settings.GoogleHasCredentials,
        googleMissingCredentials = demo.IsEnabled ? !settings.GoogleHasCredentials : settings.GoogleMissingCredentials,
        entraIdEnabled = demo.IsEnabled ? false : settings.EntraIdEnabled,
        entraIdHasCredentials = settings.EntraIdHasCredentials,
        entraIdMissingCredentials = settings.EntraIdMissingCredentials,
        allowSystemAdminLogEntryDeletion = settings.AllowSystemAdminLogEntryDeletion
    };
}

public sealed record UpdateProfileRequest(string? DisplayName);
public sealed record InviteNameRequest(string InviteToken);
public sealed record RegisterRequest(string? Email, string Password, string? DisplayName, string? InviteToken, string? VerificationToken = null);
public sealed record LoginRequest(string? Email, string Password, string? InviteToken = null);
public sealed record DemoAcknowledgeRequest(string? Confirmation);

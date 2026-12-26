using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ligare.Core.Data;
using Ligare.Core.Options;

namespace Ligare.Core.Services;

public sealed class SystemSettingsService(
    AppDbContext dbContext,
    IOptions<AuthOptions> authOptions,
    IOptions<DeploymentOptions> deploymentOptions,
    IOptions<DemoOptions> demoOptions)
{
    private const string ShowExternalAuthInfoKey = "showExternalAuthInfo";
    private const string LoginBannerKey = "loginBanner";
    private const string EnableLocalLoginKey = "enableLocalLogin";
    private const string GoogleEnabledKey = "googleEnabled";
    private const string EntraIdEnabledKey = "entraIdEnabled";
    private const string AllowSystemAdminLogEntryDeletionKey = "allowSystemAdminLogEntryDeletion";
    private const string InviteOnlyKey = "inviteOnly";
    private const string LocalInviteOnlyKey = "localInviteOnly";
    private const string ExternalInviteOnlyKey = "externalInviteOnly";
    private const string OwnerDirectoryKey = "allowOwnerDirectory";
    private const string AdminInvitesOnlyKey = "adminInvitesOnly";
    private const int MaxLoginBannerLength = 2000;

    public async Task<SystemSettingsSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        var auth = authOptions.Value;
        var adminPrefJson = await dbContext.UserPreferences
            .AsNoTracking()
            .Join(
                dbContext.Users.AsNoTracking().Where(u => u.IsSystemAdmin),
                p => p.UserId,
                u => u.Id,
                (p, _) => new { p.PreferencesJson, p.UpdatedUtc })
            .OrderByDescending(x => x.UpdatedUtc)
            .Select(x => x.PreferencesJson)
            .FirstOrDefaultAsync(cancellationToken);

        return ParseSnapshot(adminPrefJson, auth);
    }

    public async Task<SystemSettingsSnapshot> UpdateAsync(
        Guid adminUserId,
        UpdateSystemSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        var auth = authOptions.Value;
        var current = await GetAsync(cancellationToken);

        if (current.DemoMode && (request.LocalInviteOnly.HasValue || request.ExternalInviteOnly.HasValue
            || request.InviteOnly.HasValue))
            throw new ValidationException("Registration policies are locked in demo mode.", "registrationMode");

        var showExternalAuthInfo = request.ShowExternalAuthInfo ?? current.ShowExternalAuthInfo;
        var loginBanner = (request.LoginBanner ?? current.LoginBanner).Trim();
        if (loginBanner.Length > MaxLoginBannerLength)
        {
            throw new ValidationException(
                $"Login banner must be {MaxLoginBannerLength} characters or fewer.",
                "loginBanner");
        }

        var enableLocalLogin = request.EnableLocalLogin ?? current.EnableLocalLogin;
        var rawGoogleEnabled = request.GoogleEnabled ?? (current.GoogleEnabled || current.GoogleMissingCredentials);
        var rawEntraEnabled = request.EntraIdEnabled ?? (current.EntraIdEnabled || current.EntraIdMissingCredentials);
        var allowLogDelete = request.AllowSystemAdminLogEntryDeletion ?? current.AllowSystemAdminLogEntryDeletion;

        if (rawGoogleEnabled && !auth.Google.HasCredentials)
        {
            throw new ValidationException(
                "Google sign-in requires ClientId and ClientSecret in server configuration before it can be enabled.",
                "googleEnabled");
        }

        if (rawEntraEnabled && !auth.EntraId.HasCredentials)
        {
            throw new ValidationException(
                "Microsoft Entra ID sign-in requires TenantId, ClientId, and ClientSecret in server configuration before it can be enabled.",
                "entraIdEnabled");
        }

        var effectiveGoogle = rawGoogleEnabled && auth.Google.HasCredentials;
        var effectiveEntra = rawEntraEnabled && auth.EntraId.HasCredentials;

        if (!enableLocalLogin && !effectiveGoogle && !effectiveEntra)
        {
            throw new ValidationException(
                "At least one sign-in method (Local, Google, or Microsoft Entra ID) must remain enabled.",
                "enableLocalLogin");
        }

        var pref = await dbContext.UserPreferences
            .FirstOrDefaultAsync(p => p.UserId == adminUserId, cancellationToken);

        JsonObject root;
        if (pref is null)
        {
            root = new JsonObject();
            pref = new UserPreference
            {
                UserId = adminUserId,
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

        // Older clients set both policies together.
        if ((request.LocalInviteOnly ?? request.InviteOnly) is bool local)
            root[LocalInviteOnlyKey] = local;
        if ((request.ExternalInviteOnly ?? request.InviteOnly) is bool external)
            root[ExternalInviteOnlyKey] = external;
        if (request.AllowOwnerDirectory.HasValue)
            root[OwnerDirectoryKey] = request.AllowOwnerDirectory.Value;
        if (request.AdminInvitesOnly.HasValue)
            root[AdminInvitesOnlyKey] = request.AdminInvitesOnly.Value;
        if (request.ShowExternalAuthInfo.HasValue)
            root[ShowExternalAuthInfoKey] = showExternalAuthInfo;
        if (request.LoginBanner is not null)
            root[LoginBannerKey] = loginBanner;
        if (request.EnableLocalLogin.HasValue)
            root[EnableLocalLoginKey] = enableLocalLogin;
        if (request.GoogleEnabled.HasValue)
            root[GoogleEnabledKey] = rawGoogleEnabled;
        if (request.EntraIdEnabled.HasValue)
            root[EntraIdEnabledKey] = rawEntraEnabled;
        if (request.AllowSystemAdminLogEntryDeletion.HasValue)
            root[AllowSystemAdminLogEntryDeletionKey] = allowLogDelete;

        pref.PreferencesJson = root.ToJsonString();
        pref.UpdatedUtc = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        return ParseSnapshot(pref.PreferencesJson, auth);
    }

    private SystemSettingsSnapshot ParseSnapshot(string? json, AuthOptions auth)
    {
        var showExternalAuthInfo = true;
        var loginBanner = string.Empty;
        var enableLocalLogin = auth.EnableLocalLogin;
        var rawGoogleEnabled = auth.Google.Enabled;
        var rawEntraEnabled = auth.EntraId.Enabled;
        var allowLogDelete = false;
        var inviteOnly = string.Equals(auth.RegistrationMode, RegistrationModes.InviteOnly, StringComparison.OrdinalIgnoreCase);
        var localInviteOnly = inviteOnly;
        var externalInviteOnly = inviteOnly;
        var demo = demoOptions.Value.IsEnabled;
        var adminInvitesOnly = demo;
        var allowOwnerDirectory = false;

        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var root = doc.RootElement;
                    if (TryGetBool(root, InviteOnlyKey, out var restricted))
                        localInviteOnly = externalInviteOnly = restricted;
                    if (TryGetBool(root, LocalInviteOnlyKey, out var local))
                        localInviteOnly = local;
                    if (TryGetBool(root, ExternalInviteOnlyKey, out var external))
                        externalInviteOnly = external;
                    if (TryGetBool(root, OwnerDirectoryKey, out var ownerDirectory))
                        allowOwnerDirectory = ownerDirectory;
                    if (TryGetBool(root, AdminInvitesOnlyKey, out var adminsOnly))
                        adminInvitesOnly = adminsOnly;
                    if (TryGetBool(root, ShowExternalAuthInfoKey, out var bShow))
                        showExternalAuthInfo = bShow;
                    if (root.TryGetProperty(LoginBannerKey, out var bannerProp) && bannerProp.ValueKind == JsonValueKind.String)
                        loginBanner = bannerProp.GetString()?.Trim() ?? string.Empty;
                    if (TryGetBool(root, EnableLocalLoginKey, out var bLocal))
                        enableLocalLogin = bLocal;
                    if (TryGetBool(root, GoogleEnabledKey, out var bGoogle))
                        rawGoogleEnabled = bGoogle;
                    if (TryGetBool(root, EntraIdEnabledKey, out var bEntra))
                        rawEntraEnabled = bEntra;
                    if (TryGetBool(root, AllowSystemAdminLogEntryDeletionKey, out var bLogDelete))
                        allowLogDelete = bLogDelete;
                }
            }
            catch (JsonException)
            {
                // Fall back to defaults if stored preferences JSON is malformed.
            }
        }

        // Demo overrides must not change the stored policy for normal deployments.
        var singleUser = deploymentOptions.Value.IsPersonalMode
            || string.Equals(auth.RegistrationMode, RegistrationModes.SingleUser, StringComparison.OrdinalIgnoreCase);
        string Mode(bool restricted) => singleUser ? RegistrationModes.SingleUser
            : restricted ? RegistrationModes.InviteOnly : RegistrationModes.Open;

        return new SystemSettingsSnapshot(
            ShowExternalAuthInfo: showExternalAuthInfo,
            LoginBanner: loginBanner,
            EnableLocalLogin: demo || enableLocalLogin,
            GoogleEnabled: rawGoogleEnabled && auth.Google.HasCredentials,
            GoogleHasCredentials: auth.Google.HasCredentials,
            GoogleMissingCredentials: rawGoogleEnabled && !auth.Google.HasCredentials,
            EntraIdEnabled: rawEntraEnabled && auth.EntraId.HasCredentials,
            EntraIdHasCredentials: auth.EntraId.HasCredentials,
            EntraIdMissingCredentials: rawEntraEnabled && !auth.EntraId.HasCredentials,
            AllowSystemAdminLogEntryDeletion: allowLogDelete,
            DemoMode: demo,
            LocalRegistrationMode: demo ? RegistrationModes.InviteOnly : Mode(localInviteOnly),
            ExternalRegistrationMode: demo ? RegistrationModes.Open : Mode(externalInviteOnly),
            AdminInvitesOnly: adminInvitesOnly,
            AllowOwnerDirectory: allowOwnerDirectory);
    }

    private static bool TryGetBool(JsonElement root, string key, out bool value)
    {
        if (root.TryGetProperty(key, out var prop)
            && (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False))
        {
            value = prop.GetBoolean();
            return true;
        }

        value = false;
        return false;
    }
}

public sealed record SystemSettingsSnapshot(
    bool ShowExternalAuthInfo,
    string LoginBanner,
    bool EnableLocalLogin,
    bool GoogleEnabled,
    bool GoogleHasCredentials,
    bool GoogleMissingCredentials,
    bool EntraIdEnabled,
    bool EntraIdHasCredentials,
    bool EntraIdMissingCredentials,
    bool AllowSystemAdminLogEntryDeletion,
    bool DemoMode,
    string LocalRegistrationMode,
    string ExternalRegistrationMode,
    bool AdminInvitesOnly,
    bool AllowOwnerDirectory)
{
    public bool CanBrowseUsers(bool isAdmin, string? role) =>
        RegistrationMode != RegistrationModes.SingleUser && role is not null &&
        (isAdmin || (AllowOwnerDirectory && WorkspaceRoles.IsOwner(role)));

    // Retain the single mode for clients that only use it to display the local form.
    public string RegistrationMode => DemoMode ? ExternalRegistrationMode : LocalRegistrationMode;
    public bool InviteOnly => RegistrationMode == RegistrationModes.InviteOnly;
}

public sealed record UpdateSystemSettingsRequest(
    bool? ShowExternalAuthInfo = null,
    string? LoginBanner = null,
    bool? EnableLocalLogin = null,
    bool? GoogleEnabled = null,
    bool? EntraIdEnabled = null,
    bool? AllowSystemAdminLogEntryDeletion = null,
    bool? InviteOnly = null,
    bool? LocalInviteOnly = null,
    bool? ExternalInviteOnly = null,
    bool? AdminInvitesOnly = null,
    bool? AllowOwnerDirectory = null);

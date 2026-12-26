using Microsoft.AspNetCore.Identity;

namespace Ligare.Core.Data;

public static class WorkspaceRoles
{
    public const string Owner = "Owner";
    public const string Editor = "Editor";
    public const string Viewer = "Viewer";

    public static bool CanWrite(string? role) =>
        string.Equals(role, Owner, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, Editor, StringComparison.OrdinalIgnoreCase);

    public static bool IsOwner(string? role) =>
        string.Equals(role, Owner, StringComparison.OrdinalIgnoreCase);

    public static bool IsValid(string? role) =>
        string.Equals(role, Owner, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, Editor, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, Viewer, StringComparison.OrdinalIgnoreCase);
}

public sealed class AppUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    public bool HasCustomDisplayName { get; set; }

    public bool IsSystemAdmin { get; set; }

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public DateTime? LastLoginUtc { get; set; }

    public List<WorkspaceMember> WorkspaceMemberships { get; set; } = [];

    public List<ApiToken> ApiTokens { get; set; } = [];

    public UserPreference? Preference { get; set; }
}

public sealed class Workspace
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public bool IsPersonal { get; set; }

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public List<WorkspaceMember> Members { get; set; } = [];

    public List<WorkspaceInvite> Invites { get; set; } = [];
}

public sealed class WorkspaceMember
{
    public Guid WorkspaceId { get; set; }

    public Workspace? Workspace { get; set; }

    public Guid UserId { get; set; }

    public AppUser? User { get; set; }

    public string Role { get; set; } = WorkspaceRoles.Editor;

    public DateTime JoinedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class WorkspaceInvite
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? WorkspaceId { get; set; }

    public Workspace? Workspace { get; set; }

    public string Email { get; set; } = string.Empty;

    public string Role { get; set; } = WorkspaceRoles.Editor;

    public string TokenHash { get; set; } = string.Empty;

    public Guid InvitedByUserId { get; set; }

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public DateTime ExpiresUtc { get; set; } = DateTime.UtcNow.AddDays(7);

    public DateTime? AcceptedUtc { get; set; }
}

public sealed class ApiToken
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public AppUser? User { get; set; }

    public Guid? WorkspaceId { get; set; }

    public Workspace? Workspace { get; set; }

    public string Name { get; set; } = string.Empty;

    public string TokenPrefix { get; set; } = string.Empty;

    public string TokenHash { get; set; } = string.Empty;

    /// <summary>Comma-separated scopes, e.g. "read" or "read,write".</summary>
    public string Scopes { get; set; } = "read,write";

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ExpiresUtc { get; set; }

    public DateTime? RevokedUtc { get; set; }

    public DateTime? LastUsedUtc { get; set; }

    public bool HasScope(string scope) =>
        Scopes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(s => string.Equals(s, scope, StringComparison.OrdinalIgnoreCase));
}

public sealed class UserPreference
{
    public Guid UserId { get; set; }

    public AppUser? User { get; set; }

    public string PreferencesJson { get; set; } = "{}";

    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

namespace Photino.Okf_Todo.Data;

public interface IWorkspaceScoped
{
    Guid WorkspaceId { get; set; }
}

public interface ICurrentUserContext
{
    bool IsAuthenticated { get; }

    Guid? UserId { get; }

    string? Email { get; }

    string? DisplayName { get; }

    bool IsSystemAdmin { get; }

    Guid? WorkspaceId { get; }

    string? WorkspaceRole { get; }

    /// <summary>True when running as a trusted system operation (migrations, seeding, tests).</summary>
    bool BypassTenantFilter { get; }

    bool CanWriteWorkspace => BypassTenantFilter || WorkspaceRoles.CanWrite(WorkspaceRole);

    bool IsWorkspaceOwner => BypassTenantFilter || WorkspaceRoles.IsOwner(WorkspaceRole);
}

public sealed class AmbientUserContext : ICurrentUserContext
{
    public bool IsAuthenticated { get; set; }

    public Guid? UserId { get; set; }

    public string? Email { get; set; }

    public string? DisplayName { get; set; }

    public bool IsSystemAdmin { get; set; }

    public Guid? WorkspaceId { get; set; }

    public string? WorkspaceRole { get; set; }

    public bool BypassTenantFilter { get; set; }

    public static AmbientUserContext System(Guid? workspaceId = null) => new()
    {
        IsAuthenticated = true,
        IsSystemAdmin = true,
        WorkspaceId = workspaceId,
        WorkspaceRole = WorkspaceRoles.Owner,
        BypassTenantFilter = workspaceId is null
    };
}

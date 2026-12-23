using Photino.Okf_Todo.Data;

namespace OkfTodo.Web.Security;

public sealed class HttpCurrentUserContext : ICurrentUserContext
{
    public bool IsAuthenticated { get; set; }

    public Guid? UserId { get; set; }

    public string? Email { get; set; }

    public string? DisplayName { get; set; }

    public bool IsSystemAdmin { get; set; }

    public Guid? WorkspaceId { get; set; }

    public string? WorkspaceRole { get; set; }

    public bool BypassTenantFilter { get; set; }

    public bool IsApiTokenAuth { get; set; }

    public bool CanWriteWorkspace => BypassTenantFilter || WorkspaceRoles.CanWrite(WorkspaceRole);

    public bool IsWorkspaceOwner => BypassTenantFilter || WorkspaceRoles.IsOwner(WorkspaceRole);
}

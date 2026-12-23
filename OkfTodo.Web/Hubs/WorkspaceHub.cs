using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Photino.Okf_Todo.Data;
using Photino.Okf_Todo.Services;

namespace OkfTodo.Web.Hubs;

[Authorize]
public sealed class WorkspaceHub(
    ICurrentUserContext currentUser,
    WorkspaceService workspaceService) : Hub
{
    public static string GroupName(Guid workspaceId) => $"ws:{workspaceId:N}";

    public async Task JoinWorkspace(Guid workspaceId)
    {
        if (currentUser.UserId is not Guid userId)
        {
            throw new HubException("Authentication required.");
        }

        var membership = await workspaceService.GetMembershipAsync(userId, workspaceId);
        if (membership is null)
        {
            throw new HubException("Access denied to workspace.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(workspaceId));
    }

    public Task LeaveWorkspace(Guid workspaceId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(workspaceId));
}

public interface IWorkspaceChangeNotifier
{
    Task NotifyWorkspaceChangedAsync(Guid workspaceId, string eventType, object? payload, CancellationToken cancellationToken = default);
}

public sealed class SignalRWorkspaceChangeNotifier(IHubContext<WorkspaceHub> hubContext) : IWorkspaceChangeNotifier
{
    public Task NotifyWorkspaceChangedAsync(
        Guid workspaceId,
        string eventType,
        object? payload,
        CancellationToken cancellationToken = default)
    {
        return hubContext.Clients
            .Group(WorkspaceHub.GroupName(workspaceId))
            .SendAsync("WorkspaceChanged", new { workspaceId, eventType, payload, timestampUtc = DateTime.UtcNow }, cancellationToken);
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Ligare.Core.Data;

namespace Ligare.Core.Services;

public sealed partial class WorkspaceService(AppDbContext dbContext)
{
    public async Task<Workspace> EnsurePersonalWorkspaceAsync(AppUser user, CancellationToken cancellationToken = default)
    {
        var existing = await dbContext.WorkspaceMembers
            .IgnoreQueryFilters()
            .Include(m => m.Workspace)
            .Where(m => m.UserId == user.Id && m.Workspace != null && m.Workspace.IsPersonal)
            .Select(m => m.Workspace!)
            .FirstOrDefaultAsync(cancellationToken);

        if (existing is not null)
        {
            return existing;
        }

        var name = string.IsNullOrWhiteSpace(user.DisplayName)
            ? "Personal"
            : $"{user.DisplayName}'s Workspace";
        var workspace = new Workspace
        {
            Id = Guid.NewGuid(),
            Name = name,
            Slug = await GenerateUniqueSlugAsync(user.UserName ?? user.Email ?? "personal", cancellationToken),
            IsPersonal = true,
            CreatedUtc = DateTime.UtcNow
        };

        dbContext.Workspaces.Add(workspace);
        dbContext.WorkspaceMembers.Add(new WorkspaceMember
        {
            WorkspaceId = workspace.Id,
            UserId = user.Id,
            Role = WorkspaceRoles.Owner,
            JoinedUtc = DateTime.UtcNow
        });

        await EnsureDefaultTaskListForWorkspaceAsync(workspace.Id, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return workspace;
    }

    public async Task<WorkspaceDto> CreateSharedWorkspaceAsync(
        Guid ownerUserId,
        string name,
        CancellationToken cancellationToken = default)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ValidationException("Workspace name is required.", "name");
        }

        if (trimmed.Length > 200)
        {
            throw new ValidationException("Workspace name cannot exceed 200 characters.", "name");
        }

        var workspace = new Workspace
        {
            Id = Guid.NewGuid(),
            Name = trimmed,
            Slug = await GenerateUniqueSlugAsync(trimmed, cancellationToken),
            IsPersonal = false,
            CreatedUtc = DateTime.UtcNow
        };

        dbContext.Workspaces.Add(workspace);
        dbContext.WorkspaceMembers.Add(new WorkspaceMember
        {
            WorkspaceId = workspace.Id,
            UserId = ownerUserId,
            Role = WorkspaceRoles.Owner,
            JoinedUtc = DateTime.UtcNow
        });

        await EnsureDefaultTaskListForWorkspaceAsync(workspace.Id, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new WorkspaceDto(workspace.Id, workspace.Name, workspace.Slug, workspace.IsPersonal, WorkspaceRoles.Owner, 1);
    }

    public async Task<IReadOnlyList<WorkspaceDto>> GetUserWorkspacesAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.WorkspaceMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.Workspace != null)
            .OrderByDescending(m => m.Workspace!.IsPersonal)
            .ThenBy(m => m.Workspace!.Name)
            .Select(m => new WorkspaceDto(
                m.WorkspaceId,
                m.Workspace!.Name,
                m.Workspace.Slug,
                m.Workspace.IsPersonal,
                m.Role,
                m.Workspace.Members.Count))
            .ToListAsync(cancellationToken);
    }

    public async Task<WorkspaceMember?> GetMembershipAsync(
        Guid userId,
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.WorkspaceMembers
            .AsNoTracking()
            .SingleOrDefaultAsync(m => m.UserId == userId && m.WorkspaceId == workspaceId, cancellationToken);
    }

    public async Task<IReadOnlyList<WorkspaceMemberDto>> GetMembersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.WorkspaceMembers
            .AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId && m.User != null)
            .OrderBy(m => m.User!.DisplayName)
            .Select(m => new WorkspaceMemberDto(
                m.UserId,
                m.User!.Email ?? string.Empty,
                m.User.DisplayName,
                m.Role,
                m.JoinedUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<WorkspaceInviteCreatedDto> CreateInviteAsync(
        Guid? workspaceId,
        string email,
        string role,
        Guid invitedByUserId,
        int expiresInDays = 7,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedEmail) || !normalizedEmail.Contains('@'))
        {
            throw new ValidationException("A valid email address is required.", "email");
        }

        if (!WorkspaceRoles.IsValid(role))
        {
            throw new ValidationException("Invalid workspace role.", "role");
        }

        var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var tokenHash = HashToken(rawToken);
        var now = DateTime.UtcNow;

        var invite = new WorkspaceInvite
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Email = normalizedEmail,
            Role = role,
            TokenHash = tokenHash,
            InvitedByUserId = invitedByUserId,
            CreatedUtc = now,
            ExpiresUtc = now.AddDays(Math.Clamp(expiresInDays, 1, 90))
        };

        dbContext.WorkspaceInvites.Add(invite);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new WorkspaceInviteCreatedDto(
            invite.Id,
            invite.WorkspaceId,
            invite.Email,
            invite.Role,
            rawToken,
            invite.ExpiresUtc);
    }

    public async Task<WorkspaceInvite?> FindValidInviteAsync(
        string? rawToken,
        string? email,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(rawToken))
        {
            var hash = HashToken(rawToken.Trim());
            var byToken = await dbContext.WorkspaceInvites
                .SingleOrDefaultAsync(
                    i => i.TokenHash == hash && i.AcceptedUtc == null && i.ExpiresUtc > now,
                    cancellationToken);
            if (byToken is not null)
            {
                if (string.IsNullOrWhiteSpace(email)
                    || string.Equals(byToken.Email, email.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return byToken;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            var normalizedEmail = email.Trim().ToLowerInvariant();
            return await dbContext.WorkspaceInvites
                .Where(i => i.Email == normalizedEmail && i.AcceptedUtc == null && i.ExpiresUtc > now)
                .OrderByDescending(i => i.CreatedUtc)
                .FirstOrDefaultAsync(cancellationToken);
        }

        return null;
    }

    public async Task AcceptInviteAsync(
        WorkspaceInvite invite,
        AppUser user,
        CancellationToken cancellationToken = default)
    {
        invite.AcceptedUtc = DateTime.UtcNow;

        if (invite.WorkspaceId is Guid workspaceId)
        {
            var exists = await dbContext.WorkspaceMembers
                .AnyAsync(m => m.WorkspaceId == workspaceId && m.UserId == user.Id, cancellationToken);
            if (!exists)
            {
                dbContext.WorkspaceMembers.Add(new WorkspaceMember
                {
                    WorkspaceId = workspaceId,
                    UserId = user.Id,
                    Role = invite.Role,
                    JoinedUtc = DateTime.UtcNow
                });
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateMemberRoleAsync(
        Guid workspaceId,
        Guid targetUserId,
        string newRole,
        CancellationToken cancellationToken = default)
    {
        if (!WorkspaceRoles.IsValid(newRole))
        {
            throw new ValidationException("Invalid role.", "role");
        }

        var member = await dbContext.WorkspaceMembers
            .SingleOrDefaultAsync(m => m.WorkspaceId == workspaceId && m.UserId == targetUserId, cancellationToken)
            ?? throw new ValidationException("Member not found.", "userId");

        if (WorkspaceRoles.IsOwner(member.Role) && !WorkspaceRoles.IsOwner(newRole))
        {
            var ownerCount = await dbContext.WorkspaceMembers
                .CountAsync(m => m.WorkspaceId == workspaceId && m.Role == WorkspaceRoles.Owner, cancellationToken);
            if (ownerCount <= 1)
            {
                throw new ValidationException("A workspace must have at least one owner.", "role");
            }
        }

        member.Role = newRole;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveMemberAsync(
        Guid workspaceId,
        Guid targetUserId,
        CancellationToken cancellationToken = default)
    {
        var member = await dbContext.WorkspaceMembers
            .SingleOrDefaultAsync(m => m.WorkspaceId == workspaceId && m.UserId == targetUserId, cancellationToken)
            ?? throw new ValidationException("Member not found.", "userId");

        if (WorkspaceRoles.IsOwner(member.Role))
        {
            var ownerCount = await dbContext.WorkspaceMembers
                .CountAsync(m => m.WorkspaceId == workspaceId && m.Role == WorkspaceRoles.Owner, cancellationToken);
            if (ownerCount <= 1)
            {
                throw new ValidationException("Cannot remove the last owner of a workspace.", "userId");
            }
        }

        dbContext.WorkspaceMembers.Remove(member);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> EnsureDefaultListsForAllWorkspacesAsync(CancellationToken cancellationToken = default)
    {
        var workspaceIdsWithoutLists = await dbContext.Workspaces
            .AsNoTracking()
            .Where(w => !dbContext.TaskLists.IgnoreQueryFilters().Any(l => l.WorkspaceId == w.Id))
            .Select(w => w.Id)
            .ToListAsync(cancellationToken);

        if (workspaceIdsWithoutLists.Count == 0)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        foreach (var workspaceId in workspaceIdsWithoutLists)
        {
            dbContext.TaskLists.Add(new TaskList
            {
                WorkspaceId = workspaceId,
                Name = TaskListService.DefaultListName,
                SortOrder = 10,
                CreatedAt = now,
                UpdatedAt = now
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return workspaceIdsWithoutLists.Count;
    }

    private async Task EnsureDefaultTaskListForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var hasList = await dbContext.TaskLists
            .IgnoreQueryFilters()
            .AnyAsync(l => l.WorkspaceId == workspaceId, cancellationToken);
        if (!hasList)
        {
            var now = DateTime.UtcNow;
            dbContext.TaskLists.Add(new TaskList
            {
                WorkspaceId = workspaceId,
                Name = TaskListService.DefaultListName,
                SortOrder = 10,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
    }

    private async Task<string> GenerateUniqueSlugAsync(string seed, CancellationToken cancellationToken)
    {
        var baseSlug = NonSlugRegex().Replace(seed.Trim().ToLowerInvariant(), "-").Trim('-');
        if (string.IsNullOrWhiteSpace(baseSlug))
        {
            baseSlug = "workspace";
        }

        if (baseSlug.Length > 60)
        {
            baseSlug = baseSlug[..60].TrimEnd('-');
        }

        var candidate = baseSlug;
        var suffix = 1;
        while (await dbContext.Workspaces.AnyAsync(w => w.Slug == candidate, cancellationToken))
        {
            candidate = $"{baseSlug}-{suffix++}";
        }

        return candidate;
    }

    public static string HashToken(string rawToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))).ToLowerInvariant();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugRegex();
}

public sealed record WorkspaceDto(
    Guid Id,
    string Name,
    string Slug,
    bool IsPersonal,
    string Role,
    int MemberCount);

public sealed record WorkspaceMemberDto(
    Guid UserId,
    string Email,
    string DisplayName,
    string Role,
    DateTime JoinedUtc);

public sealed record WorkspaceInviteCreatedDto(
    Guid Id,
    Guid? WorkspaceId,
    string Email,
    string Role,
    string Token,
    DateTime ExpiresUtc);

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ligare.Core.Data;
using Ligare.Core.Options;

namespace Ligare.Core.Services;

public sealed record InviteIdentity(Guid Id, string Email, string? DisplayName = null);
public sealed record ValidatedInvite(WorkspaceInvite Invitation, string? DisplayName);

public interface IInviteCodeProtector
{
    string Protect(InviteIdentity identity);
    InviteIdentity? Read(string code);
}

public sealed partial class WorkspaceService(AppDbContext dbContext, IOptions<DemoOptions> demoOptions,
    IInviteCodeProtector codes)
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

    public async Task AddExistingMemberAsync(Guid workspaceId, Guid userId, string role, Guid addedBy,
        CancellationToken ct)
    {
        if (!WorkspaceRoles.IsValid(role))
            throw new ValidationException("Invalid workspace role.", "role");

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        var email = await dbContext.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(email))
            throw new ValidationException("This account is no longer available.", "userId");
        if (await dbContext.WorkspaceMembers.AnyAsync(m => m.WorkspaceId == workspaceId && m.UserId == userId, ct))
            throw new ValidationException("This person already belongs to the workspace.", "userId");

        var now = DateTime.UtcNow;
        if (demoOptions.Value.IsEnabled)
        {
            // Record an already accepted invitation for the shared demo allowance. No link is issued.
            var normalizedEmail = email.Trim().ToLowerInvariant();
            await CheckDemoLimitAsync(addedBy, normalizedEmail, now, ct);
            dbContext.WorkspaceInvites.Add(new WorkspaceInvite
            {
                WorkspaceId = workspaceId, Email = normalizedEmail, Role = role, InvitedByUserId = addedBy,
                TokenHash = HashToken(Guid.NewGuid().ToString()), CreatedUtc = now, AcceptedUtc = now, ExpiresUtc = now
            });
        }
        dbContext.WorkspaceMembers.Add(new WorkspaceMember
        {
            WorkspaceId = workspaceId, UserId = userId, Role = role, JoinedUtc = now
        });
        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task CheckDemoLimitAsync(Guid invitedByUserId, string normalizedEmail, DateTime now,
        CancellationToken cancellationToken)
    {
        if (demoOptions.Value.IsEnabled)
        {
            var limit = demoOptions.Value.MaxInvitedUsersPerUser;
            if (limit <= 0)
                throw new ValidationException("Invitations are disabled on this demo server.", "email");

            var recipients = dbContext.WorkspaceInvites
                .Where(i => i.InvitedByUserId == invitedByUserId && (i.AcceptedUtc != null || i.ExpiresUtc > now))
                .Select(i => i.Email).Distinct();
            if (!await recipients.ContainsAsync(normalizedEmail, cancellationToken)
                && await recipients.CountAsync(cancellationToken) >= limit)
            {
                var people = limit == 1 ? "1 person" : $"{limit} people";
                throw new ValidationException(
                    $"You have reached the demo limit of {people} across all workspaces. You can still invite the same people again.",
                    "email");
            }
        }
    }

    public async Task<WorkspaceInviteCreatedDto> CreateInviteAsync(
        Guid? workspaceId,
        string email,
        string role,
        Guid invitedByUserId,
        string? displayName = null,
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

        var name = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
        if (name is not null && (name.Length > 200 || name.Any(char.IsControl)))
            throw new ValidationException("Enter a display name of at most 200 characters.", "displayName");
        if (normalizedEmail.Length > 256)
            throw new ValidationException("Email addresses must be at most 256 characters.", "email");

        // A concurrent request must not be able to claim the same last slot.
        var demo = demoOptions.Value;
        await using var transaction = demo.IsEnabled
            ? await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;
        var now = DateTime.UtcNow;
        await CheckDemoLimitAsync(invitedByUserId, normalizedEmail, now, cancellationToken);

        var id = Guid.NewGuid();
        var rawToken = codes.Protect(new InviteIdentity(id, normalizedEmail, name));
        var tokenHash = HashToken(rawToken);

        var invite = new WorkspaceInvite
        {
            Id = id,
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

        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        return new WorkspaceInviteCreatedDto(
            invite.Id,
            invite.WorkspaceId,
            invite.Email,
            invite.Role,
            rawToken,
            invite.ExpiresUtc);
    }

    public async Task<ValidatedInvite?> FindValidInviteAsync(
        string? rawToken,
        string? email,
        CancellationToken cancellationToken = default,
        bool requireAdmin = false)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || rawToken.Length > 8192)
            return null;

        var code = rawToken.Trim();
        var hash = HashToken(code);
        var now = DateTime.UtcNow;
        var invite = await dbContext.WorkspaceInvites.SingleOrDefaultAsync(
            i => i.TokenHash == hash && i.AcceptedUtc == null && i.ExpiresUtc > now
                && (!requireAdmin || dbContext.Users.Any(u => u.Id == i.InvitedByUserId && u.IsSystemAdmin)),
            cancellationToken);
        if (invite is null || (!string.IsNullOrWhiteSpace(email)
            && !string.Equals(email.Trim(), invite.Email, StringComparison.OrdinalIgnoreCase)))
            return null;

        // Previously issued codes were 24 random bytes encoded as lowercase hex.
        if (code.Length == 48 && code.All(Uri.IsHexDigit))
            return new ValidatedInvite(invite, null);

        var identity = codes.Read(code);
        return identity is not null && identity.Id == invite.Id && identity.Email == invite.Email
            ? new ValidatedInvite(invite, identity.DisplayName)
            : null;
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

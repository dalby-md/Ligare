using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Photino.Okf_Todo.Data;

namespace Photino.Okf_Todo.Services;

public sealed class ApiTokenService(AppDbContext dbContext)
{
    public const string TokenPrefixMarker = "okf_pat_";

    public async Task<ApiTokenCreatedDto> CreateAsync(
        Guid userId,
        Guid? workspaceId,
        string name,
        string scopes,
        DateTime? expiresUtc,
        CancellationToken cancellationToken = default)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            throw new ValidationException("Token name is required.", "name");
        }

        if (workspaceId is Guid wsId)
        {
            var isMember = await dbContext.WorkspaceMembers
                .AnyAsync(m => m.UserId == userId && m.WorkspaceId == wsId, cancellationToken);
            if (!isMember)
            {
                throw new ValidationException("You are not a member of the selected workspace.", "workspaceId");
            }
        }

        var normalizedScopes = NormalizeScopes(scopes);
        var secretPart = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var rawToken = $"{TokenPrefixMarker}{secretPart}";
        var prefix = rawToken[..Math.Min(16, rawToken.Length)];
        var hash = WorkspaceService.HashToken(rawToken);

        var entity = new ApiToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            WorkspaceId = workspaceId,
            Name = trimmedName,
            TokenPrefix = prefix,
            TokenHash = hash,
            Scopes = normalizedScopes,
            CreatedUtc = DateTime.UtcNow,
            ExpiresUtc = expiresUtc
        };

        dbContext.ApiTokens.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new ApiTokenCreatedDto(
            entity.Id,
            entity.Name,
            entity.TokenPrefix,
            rawToken,
            entity.WorkspaceId,
            entity.Scopes,
            entity.CreatedUtc,
            entity.ExpiresUtc);
    }

    public async Task<IReadOnlyList<ApiTokenDto>> ListAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.ApiTokens
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedUtc)
            .Select(t => new ApiTokenDto(
                t.Id,
                t.Name,
                t.TokenPrefix,
                t.WorkspaceId,
                t.Workspace != null ? t.Workspace.Name : null,
                t.Scopes,
                t.CreatedUtc,
                t.ExpiresUtc,
                t.RevokedUtc,
                t.LastUsedUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task RevokeAsync(
        Guid userId,
        Guid tokenId,
        CancellationToken cancellationToken = default)
    {
        var token = await dbContext.ApiTokens
            .SingleOrDefaultAsync(t => t.Id == tokenId && t.UserId == userId, cancellationToken)
            ?? throw new ValidationException("API token not found.", "tokenId");

        if (token.RevokedUtc is null)
        {
            token.RevokedUtc = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<ValidatedApiToken?> ValidateAsync(
        string rawToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        var hash = WorkspaceService.HashToken(rawToken.Trim());
        var now = DateTime.UtcNow;

        var token = await dbContext.ApiTokens
            .Include(t => t.User)
            .SingleOrDefaultAsync(
                t => t.TokenHash == hash
                    && t.RevokedUtc == null
                    && (t.ExpiresUtc == null || t.ExpiresUtc > now),
                cancellationToken);

        if (token?.User is null)
        {
            return null;
        }

        token.LastUsedUtc = now;
        await dbContext.SaveChangesAsync(cancellationToken);

        Guid? effectiveWorkspaceId = token.WorkspaceId;
        string? role = null;

        if (effectiveWorkspaceId is Guid scopedWs)
        {
            var membership = await dbContext.WorkspaceMembers
                .AsNoTracking()
                .SingleOrDefaultAsync(m => m.UserId == token.UserId && m.WorkspaceId == scopedWs, cancellationToken);
            if (membership is null)
            {
                return null;
            }

            role = membership.Role;
        }
        else
        {
            var defaultMembership = await dbContext.WorkspaceMembers
                .AsNoTracking()
                .Include(m => m.Workspace)
                .Where(m => m.UserId == token.UserId && m.Workspace != null)
                .OrderByDescending(m => m.Workspace!.IsPersonal)
                .ThenBy(m => m.JoinedUtc)
                .FirstOrDefaultAsync(cancellationToken);

            effectiveWorkspaceId = defaultMembership?.WorkspaceId;
            role = defaultMembership?.Role;
        }

        // If token is read-only, downgrade effective role to Viewer
        if (!token.HasScope("write") && role is not null)
        {
            role = WorkspaceRoles.Viewer;
        }

        return new ValidatedApiToken(token.User, token, effectiveWorkspaceId, role);
    }

    private static string NormalizeScopes(string? scopes)
    {
        if (string.IsNullOrWhiteSpace(scopes))
        {
            return "read,write";
        }

        var parsed = scopes
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToLowerInvariant())
            .Where(s => s is "read" or "write")
            .Distinct()
            .ToList();

        return parsed.Count == 0 ? "read" : string.Join(',', parsed);
    }
}

public sealed record ApiTokenCreatedDto(
    Guid Id,
    string Name,
    string TokenPrefix,
    string RawToken,
    Guid? WorkspaceId,
    string Scopes,
    DateTime CreatedUtc,
    DateTime? ExpiresUtc);

public sealed record ApiTokenDto(
    Guid Id,
    string Name,
    string TokenPrefix,
    Guid? WorkspaceId,
    string? WorkspaceName,
    string Scopes,
    DateTime CreatedUtc,
    DateTime? ExpiresUtc,
    DateTime? RevokedUtc,
    DateTime? LastUsedUtc);

public sealed record ValidatedApiToken(
    AppUser User,
    ApiToken Token,
    Guid? EffectiveWorkspaceId,
    string? EffectiveRole);

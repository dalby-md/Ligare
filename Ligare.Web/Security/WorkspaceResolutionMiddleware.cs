using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Ligare.Core.Data;
using Ligare.Core.Services;

namespace Ligare.Web.Security;

public sealed class WorkspaceResolutionMiddleware(RequestDelegate next)
{
    public const string WorkspaceHeaderName = "X-Workspace-Id";
    public const string WorkspaceCookieName = "okf_workspace";

    public async Task InvokeAsync(
        HttpContext context,
        HttpCurrentUserContext currentUser,
        AppDbContext dbContext)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var userIdStr = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (Guid.TryParse(userIdStr, out var userId))
            {
                currentUser.IsAuthenticated = true;
                currentUser.UserId = userId;
                currentUser.Email = context.User.FindFirstValue(ClaimTypes.Email);
                currentUser.DisplayName = context.User.FindFirstValue(ClaimTypes.Name) ?? currentUser.Email;
                currentUser.IsSystemAdmin = context.User.IsInRole("SystemAdmin");

                if (context.Items.TryGetValue(PatAuthenticationHandler.ValidatedTokenItemKey, out var obj)
                    && obj is ValidatedApiToken validatedPat)
                {
                    currentUser.IsApiTokenAuth = true;
                    currentUser.IsSystemAdmin = validatedPat.User.IsSystemAdmin;
                    currentUser.WorkspaceId = validatedPat.EffectiveWorkspaceId;
                    currentUser.WorkspaceRole = validatedPat.EffectiveRole;
                }
                else
                {
                    var userRecord = await dbContext.Users
                        .AsNoTracking()
                        .Where(u => u.Id == userId)
                        .Select(u => new { u.IsSystemAdmin, u.DisplayName, u.Email })
                        .SingleOrDefaultAsync(context.RequestAborted);

                    if (userRecord is null)
                    {
                        // The account behind this cookie no longer exists (e.g. database reset or demo expiry).
                        currentUser.IsAuthenticated = false;
                        currentUser.UserId = null;
                        currentUser.Email = null;
                        currentUser.DisplayName = null;
                        currentUser.IsSystemAdmin = false;
                        currentUser.WorkspaceId = null;
                        currentUser.WorkspaceRole = null;
                        await context.SignOutAsync(IdentityConstants.ApplicationScheme);
                        context.Response.Cookies.Delete(WorkspaceCookieName);
                        context.User = new ClaimsPrincipal(new ClaimsIdentity());
                        await next(context);
                        return;
                    }

                    currentUser.IsSystemAdmin = userRecord.IsSystemAdmin;
                    currentUser.DisplayName = userRecord.DisplayName;
                    currentUser.Email = userRecord.Email;

                    var requestedWorkspaceId = TryReadRequestedWorkspaceId(context);
                    var memberships = await dbContext.WorkspaceMembers
                        .AsNoTracking()
                        .Include(m => m.Workspace)
                        .Where(m => m.UserId == userId && m.Workspace != null)
                        .OrderByDescending(m => m.Workspace!.IsPersonal)
                        .ThenBy(m => m.JoinedUtc)
                        .ToListAsync(context.RequestAborted);

                    WorkspaceMember? selected = null;
                    if (requestedWorkspaceId is Guid reqId)
                    {
                        selected = memberships.FirstOrDefault(m => m.WorkspaceId == reqId);
                        if (selected is null && CanResetWorkspaceCookie(context.Request))
                        {
                            // A removed membership must not prevent the browser from reopening the app.
                            context.Response.Cookies.Delete(WorkspaceCookieName);
                            selected = memberships.FirstOrDefault();
                        }
                        else if (selected is null)
                        {
                            // Never redirect a workspace operation to a different workspace.
                            context.Response.StatusCode = StatusCodes.Status403Forbidden;
                            await context.Response.WriteAsJsonAsync(new
                            {
                                error = "Forbidden",
                                message = "You do not have access to the requested workspace."
                            });
                            return;
                        }
                    }
                    else
                    {
                        selected = memberships.FirstOrDefault();
                    }

                    if (selected is not null)
                    {
                        currentUser.WorkspaceId = selected.WorkspaceId;
                        currentUser.WorkspaceRole = selected.Role;
                    }
                }
            }
        }

        await next(context);
    }

    private static bool CanResetWorkspaceCookie(HttpRequest request)
    {
        if (request.Headers.ContainsKey(WorkspaceHeaderName))
        {
            return false;
        }

        return (HttpMethods.IsGet(request.Method)
                && (request.Path == "/" || request.Path == "/index.html"
                    || request.Path == "/login.html" || request.Path == "/api/auth/me"))
            || (HttpMethods.IsPost(request.Method) && request.Path == "/api/auth/logout");
    }

    private static Guid? TryReadRequestedWorkspaceId(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue(WorkspaceHeaderName, out var headerValues)
            && Guid.TryParse(headerValues.FirstOrDefault(), out var headerId))
        {
            return headerId;
        }

        if (context.Request.Cookies.TryGetValue(WorkspaceCookieName, out var cookieVal)
            && Guid.TryParse(cookieVal, out var cookieId))
        {
            return cookieId;
        }

        return null;
    }
}

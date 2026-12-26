using Ligare.Core.Data;
using Ligare.Core.Services;
using Ligare.Web.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Ligare.Web.Endpoints;

public static partial class AuthEndpoints
{
    private sealed record EmailRequest(string? Email, string? InviteToken);
    private sealed record PasswordReset(Guid UserId, string Token, string Password);

    private static IResult MailUnavailable() => Results.Json(new
    {
        message = "Email delivery is unavailable. Try again later or contact your administrator."
    }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static void MapMailEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/request-verification", async (EmailRequest request, AccountMail mail,
            SystemSettingsService settings, WorkspaceService workspaces, AppDbContext db, CancellationToken ct) =>
        {
            var policy = await settings.GetAsync(ct);
            if (!mail.Ready || !policy.EnableLocalLogin) return MailUnavailable();
            var email = request.Email?.Trim().ToLowerInvariant() ?? "";
            var (invite, rejection) = await CheckRegistrationAsync(await db.Users.AnyAsync(ct),
                request.InviteToken, email, policy.LocalRegistrationMode, policy, workspaces, ct);
            if (rejection is not null || (request.InviteToken is not null && invite is null))
                return Results.BadRequest(new { message = "Check your invitation or ask the sender for a new link." });
            email = invite?.Invitation.Email ?? email;
            if (!SmtpEmailSender.IsMailbox(email))
                return Results.BadRequest(new { message = "Enter a valid email address." });
            // No password or pending account exists until the recipient follows the link.
            return await mail.VerifyAsync(email, invite?.Invitation.Id, request.InviteToken, ct)
                ? Results.Ok(new { message = "Check your inbox for a verification link. It expires in one hour." })
                : MailUnavailable();
        }).AllowAnonymous().RequireRateLimiting("auth");

        group.MapPost("/forgot-password", async (EmailRequest request, AccountMail mail,
            SystemSettingsService settings, UserManager<AppUser> users, DemoRetentionService demo, CancellationToken ct) =>
        {
            if (!mail.Ready || !(await settings.GetAsync(ct)).EnableLocalLogin) return MailUnavailable();
            var email = request.Email?.Trim();
            if (!SmtpEmailSender.IsMailbox(email))
                return Results.BadRequest(new { message = "Enter a valid email address." });
            // Avoid an immediate response for unknown addresses while a typical delivery is in flight.
            var minimumDelay = Task.Delay(TimeSpan.FromSeconds(1.5), ct);
            var user = await users.FindByEmailAsync(email!);
            if (user?.Email is not null && await users.HasPasswordAsync(user) && !await demo.IsUserExpiredAsync(user.Id, ct))
            {
                var token = await users.GeneratePasswordResetTokenAsync(user);
                await mail.ResetAsync(user.Email, user.Id, token, ct);
            }
            await minimumDelay;
            // Identical response for unknown, provider-only, throttled and undeliverable addresses.
            return Results.Ok(new { message = "If you have a local account, check your inbox for a reset link. If it doesn’t arrive, try again later or contact your administrator." });
        }).AllowAnonymous().RequireRateLimiting("auth");

        group.MapPost("/reset-password", async (PasswordReset request, AccountMail mail,
            SystemSettingsService settings, UserManager<AppUser> users, DemoRetentionService demo, CancellationToken ct) =>
        {
            if (!mail.Ready || !(await settings.GetAsync(ct)).EnableLocalLogin) return MailUnavailable();
            if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
                return Results.BadRequest(new { message = "Choose a password with at least 8 characters." });
            var user = await users.FindByIdAsync(request.UserId.ToString());
            if (user is not null && !string.IsNullOrEmpty(request.Token) && request.Token.Length <= 8192 &&
                await users.HasPasswordAsync(user) && !await demo.IsUserExpiredAsync(user.Id, ct) &&
                (await users.ResetPasswordAsync(user, request.Token, request.Password)).Succeeded)
                return Results.Ok(new { message = "Password changed. Sign in with your new password." });
            return Results.BadRequest(new { message = "This reset link is invalid or expired. Request a new link." });
        }).AllowAnonymous().RequireRateLimiting("auth");

        group.MapPost("/test-email", async (HttpContext http, HttpCurrentUserContext user, AccountMail mail,
            SystemSettingsService settings, IAntiforgery antiforgery, CancellationToken ct) =>
        {
            if (!user.IsSystemAdmin || user.IsApiTokenAuth || user.Email is null) return Results.Forbid();
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.BadRequest();
            if (!mail.Ready || !(await settings.GetAsync(ct)).EnableLocalLogin) return MailUnavailable();
            return await mail.TestAsync(user.Email, ct)
                ? Results.Ok(new { message = "Test email submitted to your sign-in address." })
                : MailUnavailable();
        }).RequireAuthorization().RequireRateLimiting("auth");
    }
}

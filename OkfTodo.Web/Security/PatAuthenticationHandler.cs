using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Photino.Okf_Todo.Services;

namespace OkfTodo.Web.Security;

public sealed class PatAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ApiTokenService apiTokenService)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "OkfPat";
    public const string ValidatedTokenItemKey = "OkfValidatedPat";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var authHeaderValues))
        {
            return AuthenticateResult.NoResult();
        }

        var header = authHeaderValues.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(header)
            || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var rawToken = header["Bearer ".Length..].Trim();
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return AuthenticateResult.Fail("Empty bearer token.");
        }

        var validated = await apiTokenService.ValidateAsync(rawToken, Context.RequestAborted);
        if (validated is null)
        {
            return AuthenticateResult.Fail("Invalid, expired, or revoked API token.");
        }

        Context.Items[ValidatedTokenItemKey] = validated;

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, validated.User.Id.ToString()),
            new(ClaimTypes.Email, validated.User.Email ?? string.Empty),
            new(ClaimTypes.Name, validated.User.DisplayName),
            new("okf:auth_type", "pat"),
            new("okf:token_id", validated.Token.Id.ToString()),
            new("okf:scopes", validated.Token.Scopes)
        };

        if (validated.User.IsSystemAdmin)
        {
            claims.Add(new Claim(ClaimTypes.Role, "SystemAdmin"));
        }

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);
        return AuthenticateResult.Success(ticket);
    }
}

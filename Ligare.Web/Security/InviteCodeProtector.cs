using System.Security.Cryptography;
using System.Text.Json;
using Ligare.Core.Services;
using Microsoft.AspNetCore.DataProtection;

namespace Ligare.Web.Security;

public sealed class InviteCodeProtector(IDataProtectionProvider provider) : IInviteCodeProtector
{
    private readonly IDataProtector protector = provider.CreateProtector("Ligare.Invitation.v1");

    public string Protect(InviteIdentity identity) =>
        protector.Protect(JsonSerializer.Serialize(identity));

    public InviteIdentity? Read(string code)
    {
        try
        {
            return JsonSerializer.Deserialize<InviteIdentity>(protector.Unprotect(code));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }
}

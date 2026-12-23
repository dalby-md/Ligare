using Photino.Okf_Todo.Data;
using Photino.Okf_Todo.Services;

namespace OkfTodo.Web.Security;

public sealed class WebPreferencePathProvider(
    ICurrentUserContext currentUser,
    IWebHostEnvironment env) : IAppPreferencePathProvider
{
    public string GetPreferencesPath()
    {
        var userKey = currentUser.UserId?.ToString("N") ?? "anonymous";
        var dir = Path.Combine(env.ContentRootPath, "data", "preferences");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{userKey}.json");
    }
}

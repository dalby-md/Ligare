namespace Ligare.Core.Options;

public sealed class EmailOptions
{
    public const string SectionName = "Email";
    public bool Enabled { get; set; }
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public bool UseStartTls { get; set; } = true;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "Ligare";
    public string PublicBaseUrl { get; set; } = "";
}

public static class DeploymentModes
{
    public const string Personal = "Personal";
    public const string MultiUser = "MultiUser";
}

public static class RegistrationModes
{
    public const string SingleUser = "SingleUser";
    public const string InviteOnly = "InviteOnly";
    public const string Open = "Open";
}

public static class DatabaseProviders
{
    public const string Sqlite = "Sqlite";
    public const string SqlServer = "SqlServer";
    public const string Postgres = "Postgres";
}

public static class AttachmentStorageModes
{
    public const string Database = "Database";
    public const string FileSystem = "FileSystem";
}

public sealed class DeploymentOptions
{
    public const string SectionName = "Deployment";

    public string Mode { get; set; } = DeploymentModes.MultiUser;

    public bool IsPersonalMode =>
        string.Equals(Mode, DeploymentModes.Personal, StringComparison.OrdinalIgnoreCase);
}

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public string Provider { get; set; } = DatabaseProviders.Sqlite;

    public string ConnectionString { get; set; } = "Data Source=data/ligare.db";

    public bool AutoMigrateOnStartup { get; set; } = true;

    public bool IsSqlServer =>
        string.Equals(Provider, DatabaseProviders.SqlServer, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Provider, "MSSQL", StringComparison.OrdinalIgnoreCase);

    public bool IsPostgres =>
        string.Equals(Provider, DatabaseProviders.Postgres, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Provider, "PostgreSQL", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Provider, "Npgsql", StringComparison.OrdinalIgnoreCase);

    public bool IsSqlite =>
        string.Equals(Provider, DatabaseProviders.Sqlite, StringComparison.OrdinalIgnoreCase);

    public string NormalizedProvider =>
        IsSqlServer ? DatabaseProviders.SqlServer
        : IsPostgres ? DatabaseProviders.Postgres
        : DatabaseProviders.Sqlite;
}

public sealed class AttachmentOptions
{
    public const string SectionName = "Attachments";

    public string Storage { get; set; } = AttachmentStorageModes.Database;

    public long MaxFileSizeBytes { get; set; } = 25 * 1024 * 1024;

    public string FileSystemRoot { get; set; } = "data/attachments";
}

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public string RegistrationMode { get; set; } = RegistrationModes.InviteOnly;

    public bool EnableLocalLogin { get; set; } = true;

    public GoogleAuthOptions Google { get; set; } = new();

    public EntraIdAuthOptions EntraId { get; set; } = new();
}

public sealed class GoogleAuthOptions
{
    public bool Enabled { get; set; }

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public bool HasCredentials =>
        !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ClientSecret);

    public bool IsConfigured => Enabled && HasCredentials;
}

public sealed class EntraIdAuthOptions
{
    public bool Enabled { get; set; }

    public string TenantId { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public bool HasCredentials =>
        !string.IsNullOrWhiteSpace(TenantId)
        && !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ClientSecret);

    public bool IsConfigured => Enabled && HasCredentials;
}

public sealed class DemoOptions
{
    public const string SectionName = "Demo";

    public int UserRetentionDays { get; set; }

    public int MaxInvitedUsersPerUser { get; set; } = 5;

    public bool IsEnabled => UserRetentionDays > 0;
}

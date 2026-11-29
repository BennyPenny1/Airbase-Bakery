namespace AirbaseBakery.Core.Options;

/// <summary>Database provider selection. Bound from the "Database" section.</summary>
public sealed class DatabaseOptions
{
    public const string Section = "Database";
    public const string Sqlite = "Sqlite";
    public const string SqlServer = "SqlServer";
    public string Provider { get; set; } = Sqlite;
}
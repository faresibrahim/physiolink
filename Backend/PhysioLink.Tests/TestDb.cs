namespace PhysioLink.Tests;

/// <summary>
/// Connection string for the integration tests that hit the local dev Postgres
/// (port 5433). The password comes from the TEST_DB_PASSWORD environment variable
/// so it is never committed; see .env.example at the repo root.
/// </summary>
internal static class TestDb
{
    public const string PasswordVariable = "TEST_DB_PASSWORD";

    // Optional: a full connection string that replaces the default, e.g. to run the
    // tests against a throwaway database. Tests that rely on the dev DB's seeded
    // clinics still need the real dev DB.
    public const string ConnectionStringVariable = "TEST_DB_CONNECTION_STRING";

    public static string ConnectionString
    {
        get
        {
            var overrideConnection = Environment.GetEnvironmentVariable(ConnectionStringVariable);
            if (!string.IsNullOrEmpty(overrideConnection))
                return overrideConnection;

            var password = Environment.GetEnvironmentVariable(PasswordVariable);
            if (string.IsNullOrEmpty(password))
            {
                throw new InvalidOperationException(
                    $"{PasswordVariable} is not set. Set it to the local dev Postgres password " +
                    $"(port 5433) before running the DB tests, e.g. in PowerShell: " +
                    $"$env:{PasswordVariable}=\"<password>\"; dotnet test");
            }

            return $"Host=localhost;Port=5433;Database=PhysioLinkDb;Username=postgres;Password={password}";
        }
    }
}

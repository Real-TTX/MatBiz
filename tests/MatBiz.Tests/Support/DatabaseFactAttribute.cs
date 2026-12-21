namespace MatBiz.Tests.Support;

/// <summary>A test that needs PostgreSQL: skipped (not failed) while <c>MATBIZ_TEST_DB</c> is not set.</summary>
public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute()
    {
        if (!TestDb.Available)
        {
            Skip = $"{TestDb.Variable} is not set: no PostgreSQL to run the application against.";
        }
    }
}

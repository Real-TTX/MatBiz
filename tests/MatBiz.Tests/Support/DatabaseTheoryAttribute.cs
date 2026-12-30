namespace MatBiz.Tests.Support;

/// <summary>A <see cref="DatabaseFactAttribute"/> with rows of data.</summary>
public sealed class DatabaseTheoryAttribute : TheoryAttribute
{
    public DatabaseTheoryAttribute()
    {
        if (!TestDb.Available)
        {
            Skip = $"{TestDb.Variable} is not set: no PostgreSQL to run the application against.";
        }
    }
}

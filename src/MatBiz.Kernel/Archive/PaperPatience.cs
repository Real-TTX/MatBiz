namespace MatBiz.Kernel.Archive;

/// <summary>
/// How long a company goes on asking its MatPaper in one go, so that one that hangs or refuses holds up nobody for long: files are sent (<see cref="ArchiveService"/>) and
/// fetched (<see cref="PaperReceiptService"/>) with one of these each. Asked between two files; a file on its way is never cut off by it.
/// </summary>
internal sealed class PaperPatience(TimeProvider clock)
{
    /// <summary>How many files in a row may fail as if nobody were there. A single one says nothing: its file may be what always fails.</summary>
    public const int FailuresInARow = 3;

    /// <summary>How long a company has for its files before the next pass goes on.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromMinutes(5);

    private readonly long _start = clock.GetTimestamp();
    private int _failures;
    private bool _refused;

    /// <summary>Whether to stop now; what is left comes in the next pass.</summary>
    public bool IsOver => _refused || _failures >= FailuresInARow || clock.GetElapsedTime(_start) >= Budget;

    /// <summary>Whether <paramref name="problem"/> looks as if nobody were there (MatPaper or the storage behind it), so that it can be gone in an hour.</summary>
    public static bool IsAway(PaperProblem problem) => problem is PaperProblem.Unreachable or PaperProblem.Busy or PaperProblem.NoPaper;

    /// <summary>MatPaper answered about a file: it is there.</summary>
    public void Answered() => _failures = 0;

    /// <summary>A file failed with <paramref name="problem"/>.</summary>
    public void Failed(PaperProblem problem)
    {
        switch (problem)
        {
            // the next file would get the same answer
            case PaperProblem.KeyRefused or PaperProblem.Certificate or PaperProblem.TooMany:
                _refused = true;
                break;
            case var _ when IsAway(problem):
                _failures++;
                break;
            default:
                Answered();
                break;
        }
    }
}

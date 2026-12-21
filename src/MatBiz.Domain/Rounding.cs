namespace MatBiz.Domain;

/// <summary>Commercial rounding: a half goes away from zero (0.125 → 0.13, -0.125 → -0.13), never to the even neighbour.</summary>
public static class Rounding
{
    /// <summary>The most digits <see cref="Commercial"/> takes (the limit of <see cref="decimal"/>).</summary>
    public const int MaxDigits = 28;

    /// <summary>Rounds <paramref name="value"/> commercially to <paramref name="digits"/> places after the point.</summary>
    /// <param name="value">The amount.</param>
    /// <param name="digits">The places after the point, 0 to <see cref="MaxDigits"/>; 2 for money.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="digits"/> is negative or above <see cref="MaxDigits"/>.</exception>
    public static decimal Commercial(decimal value, int digits = 2)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(digits);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(digits, MaxDigits);
        return Math.Round(value, digits, MidpointRounding.AwayFromZero);
    }
}

namespace MatBiz.Domain.Site;

/// <summary>Why a formula of a measurement has no result.</summary>
public enum MeasureProblem
{
    /// <summary>Nothing is there.</summary>
    Empty,

    /// <summary>It is longer than <see cref="MeasureExpression.MaxLength"/>.</summary>
    TooLong,

    /// <summary>A character that is no number, no sign and no parenthesis.</summary>
    Character,

    /// <summary>A number that is none: two separators, or a separator before three digits that could mean thousands.</summary>
    Number,

    /// <summary>A sign or a parenthesis is missing or stands where none can.</summary>
    Syntax,

    /// <summary>A division by zero.</summary>
    DivisionByZero,

    /// <summary>The result is more than <see cref="MeasureExpression.MaxQuantity"/>.</summary>
    TooLarge,
}

/// <summary>What a formula comes to.</summary>
/// <param name="Value">The quantity with three places; null when there is a <paramref name="Problem"/>.</param>
/// <param name="Problem">What is wrong; null when nothing is.</param>
public readonly record struct MeasureResult(decimal? Value, MeasureProblem? Problem);

/// <summary>
/// Works out the formula of a measurement (E-07): <c>3 × 4,20 × 2,50</c> is 31.5. It knows + - × / and parentheses and nothing else: no code is run. A comma is the decimal
/// separator and so is a point; a point before exactly three digits is refused, because <c>1.250</c> means 1250 to one person and 1.25 to another. For who writes thousands with a
/// comma the same holds for the comma. A minus may stand before a number:
/// a new sheet corrects an old one with a negative quantity.
/// </summary>
public static class MeasureExpression
{
    /// <summary>The longest formula.</summary>
    public const int MaxLength = 200;

    /// <summary>The largest quantity of a line, in both directions.</summary>
    public const decimal MaxQuantity = 9_999_999.999m;

    /// <summary>The places a quantity has.</summary>
    public const int Places = 3;

    /// <summary>Works out <paramref name="formula"/>, rounded to three places, a half away from zero.</summary>
    /// <param name="formula">What somebody typed.</param>
    /// <param name="commaGroups">Whether a comma can mean thousands to the person (in English): before exactly three digits it is refused then, as the point always is.</param>
    public static MeasureResult Evaluate(string? formula, bool commaGroups = false)
    {
        if (string.IsNullOrWhiteSpace(formula))
        {
            return new MeasureResult(null, MeasureProblem.Empty);
        }

        if (formula.Length > MaxLength)
        {
            return new MeasureResult(null, MeasureProblem.TooLong);
        }

        try
        {
            var reader = new Reader(formula, commaGroups);
            var value = Rounding.Commercial(reader.All(), Places);
            return Math.Abs(value) > MaxQuantity ? new MeasureResult(null, MeasureProblem.TooLarge) : new MeasureResult(value, null);
        }
        catch (MeasureException ex)
        {
            return new MeasureResult(null, ex.Problem);
        }
        catch (OverflowException)
        {
            return new MeasureResult(null, MeasureProblem.TooLarge);
        }
    }

    private sealed class MeasureException(MeasureProblem problem) : Exception
    {
        public MeasureProblem Problem => problem;
    }

    /// <summary>Reads a sum of products of numbers and parentheses, from left to right.</summary>
    private sealed class Reader(string text, bool commaGroups)
    {
        private int _at;

        public decimal All()
        {
            var value = Sum();
            return Next() is null ? value : throw Wrong();
        }

        private decimal Sum()
        {
            var value = Product();
            while (true)
            {
                switch (Next())
                {
                    case '+':
                        _at++;
                        value += Product();
                        break;
                    case '-':
                        _at++;
                        value -= Product();
                        break;
                    default:
                        return value;
                }
            }
        }

        private decimal Product()
        {
            var value = Factor();
            while (true)
            {
                switch (Next())
                {
                    case '*':
                        _at++;
                        value *= Factor();
                        break;
                    case '/':
                        _at++;
                        var by = Factor();
                        value = by == 0m ? throw new MeasureException(MeasureProblem.DivisionByZero) : value / by;
                        break;
                    default:
                        return value;
                }
            }
        }

        private decimal Factor()
        {
            switch (Next())
            {
                case '-':
                    _at++;
                    return -Factor();
                case '(':
                    _at++;
                    var inner = Sum();
                    if (Next() != ')')
                    {
                        throw Wrong();
                    }

                    _at++;
                    return inner;
                case '0':
                    return Number();
                default:
                    throw Wrong();
            }
        }

        private decimal Number()
        {
            var whole = 0m;
            for (; _at < text.Length && char.IsAsciiDigit(text[_at]); _at++)
            {
                whole = (whole * 10m) + (text[_at] - '0');
            }

            if (_at == text.Length || text[_at] is not (',' or '.'))
            {
                return whole;
            }

            var isPoint = text[_at++] == '.';
            var (part, unit, first) = (0m, 1m, _at);
            for (; _at < text.Length && char.IsAsciiDigit(text[_at]); _at++)
            {
                unit /= 10m;
                part += (text[_at] - '0') * unit;
            }

            var places = _at - first;
            var goesOn = _at < text.Length && text[_at] is ',' or '.';
            return places == 0 || goesOn || ((isPoint || commaGroups) && places == 3) ? throw new MeasureException(MeasureProblem.Number) : whole + part;
        }

        /// <summary>The next sign that says something, in its plain form (0 for the begin of a number); null at the end.</summary>
        private char? Next()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at]))
            {
                _at++;
            }

            return _at == text.Length ? null : text[_at] switch
            {
                '+' => '+',
                '-' or '\u2212' or '\u2013' => '-',
                '*' or '\u00d7' or '\u00b7' or '\u22c5' or 'x' or 'X' => '*',
                '/' or ':' or '\u00f7' => '/',
                '(' => '(',
                ')' => ')',
                >= '0' and <= '9' => '0',
                ',' or '.' => throw new MeasureException(MeasureProblem.Number),
                _ => throw new MeasureException(MeasureProblem.Character),
            };
        }

        /// <summary>A sign that is out of place; one that is none at all says so first.</summary>
        private static MeasureException Wrong() => new(MeasureProblem.Syntax);
    }
}

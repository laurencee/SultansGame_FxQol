using System.Globalization;

namespace SultansGameFxQol.EventSort;

/// <summary>Reads a roll formula's tokens as a linear sum of slotted card stats.</summary>
/// <remarks>
/// FuncCompare stores the formula in postfix order. A slot stat is '.', 'sN', tag code; a bare tag code is a party total, taken
/// to be the sum over the player's slotted cards but not confirmed at runtime; a number is '@' followed by its value; a function
/// call is its name, its arguments, then '#'. Shipped formulas only call 'e', the enemy total.
/// </remarks>
internal static class RollFormula
{
    public const int PartySlot = -1;

    private const string StatAccess = ".";
    private const string NumberPrefix = "@";
    private const string EnemyTotal = "e";
    private const string CallEnd = "#";

    public static bool TryRead(IReadOnlyList<string> tokens, out LinearTerms terms)
    {
        terms = default;
        var stack = new List<LinearTerms?>();

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];

            if (token is "+" or "-" or "*" or "/" or "%")
            {
                if (stack.Count < 2 || stack[^1] is not { } right || stack[^2] is not { } left) return false;

                stack.RemoveAt(stack.Count - 1);
                stack[^1] = Apply(token[0], left, right);
                continue;
            }

            switch (token)
            {
                case StatAccess:
                    const int StatAccessLength = 3;
                    if (tokens.Count - i < StatAccessLength) return false;

                    var subject = tokens[++i];
                    var tag = tokens[++i];
                    if (string.IsNullOrEmpty(subject) || string.IsNullOrEmpty(tag)) return false;

                    stack.Add(ReadStatAccess(subject, tag));
                    break;
                case NumberPrefix:
                    if (i + 1 >= tokens.Count) return false;
                    if (!double.TryParse(tokens[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return false;

                    stack.Add(LinearTerms.Number(number));
                    break;
                case EnemyTotal:
                    stack.Add(null);
                    break;
                case CallEnd:
                    // Only the enemy total ships, and it does not depend on the player's cards.
                    if (stack.Count < 2 || stack[^1] is null || stack[^2] is not null) return false;

                    stack.RemoveAt(stack.Count - 1);
                    stack[^1] = LinearTerms.Offset;
                    break;
                default:
                    stack.Add(LinearTerms.Stat(PartySlot, token));
                    break;
            }
        }

        if (stack.Count != 1 || stack[0] is not { } result) return false;

        terms = result;

        return true;
    }

    private static LinearTerms ReadStatAccess(string subject, string tag)
    {
        // Other subjects, such as counters, do not depend on slotted cards.
        if (subject.Length < 2 || subject[0] != 's') return LinearTerms.Offset;
        if (!int.TryParse(subject.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var slot) || slot < 1) return LinearTerms.Offset;

        return LinearTerms.Stat(slot - 1, tag);
    }

    private static LinearTerms Apply(char op, LinearTerms left, LinearTerms right)
    {
        switch (op)
        {
            case '+':
                return left.Add(right, 1);
            case '-':
                return left.Add(right, -1);
            case '*' when left.Value is { } factor:
                return right.Scale(factor);
            case '*' when right.Value is { } factor:
                return left.Scale(factor);
            case '/' when right.Value is { } divisor && divisor != 0:
                return left.Scale(1 / divisor);
            default:
                return left.Combine(right);
        }
    }
}

/// <summary>Coefficients of slotted card stats in a roll, the value of a known number, and whether stats combine other than by sum.</summary>
internal readonly struct LinearTerms
{
    private LinearTerms(Dictionary<(int Slot, string Tag), double>? coefficients, double? value, bool nonlinear)
    {
        Coefficients = coefficients;
        Value = value;
        Nonlinear = nonlinear;
    }

    public static LinearTerms Offset => default;

    /// <summary>Coefficient of each stat by slot index, or <see cref="RollFormula.PartySlot"/> for the total over slotted cards.</summary>
    public Dictionary<(int Slot, string Tag), double>? Coefficients { get; }

    /// <summary>The value when the operand is a known number.</summary>
    public double? Value { get; }

    /// <summary>The stats combine other than by weighted sum, e.g. multiplied together.</summary>
    public bool Nonlinear { get; }

    public static LinearTerms Number(double value) => new(null, value, nonlinear: false);

    public static LinearTerms Stat(int slot, string tag) => new(new Dictionary<(int, string), double> { [(slot, tag)] = 1 }, null, nonlinear: false);

    public LinearTerms Add(LinearTerms other, int sign)
    {
        var coefficients = Coefficients is null ? null : new Dictionary<(int, string), double>(Coefficients);

        if (other.Coefficients is { } added)
        {
            coefficients ??= new Dictionary<(int, string), double>();
            foreach (var (key, coefficient) in added) coefficients[key] = coefficients.GetValueOrDefault(key) + sign * coefficient;
        }

        var value = Value is { } left && other.Value is { } right ? left + sign * right : (double?)null;

        return new LinearTerms(coefficients, value, Nonlinear || other.Nonlinear);
    }

    public LinearTerms Scale(double factor)
    {
        if (Coefficients is not { } source) return new LinearTerms(null, Value * factor, Nonlinear);

        var coefficients = new Dictionary<(int, string), double>(source.Count);
        foreach (var (key, coefficient) in source) coefficients[key] = coefficient * factor;

        return new LinearTerms(coefficients, Value * factor, Nonlinear);
    }

    /// <summary>Joins operands of an operation that is not a weighted sum.</summary>
    public LinearTerms Combine(LinearTerms other)
    {
        var joined = Add(other, 1);
        var nonlinear = joined.Nonlinear || Coefficients is { Count: > 0 } || other.Coefficients is { Count: > 0 };

        return new LinearTerms(joined.Coefficients, value: null, nonlinear);
    }
}

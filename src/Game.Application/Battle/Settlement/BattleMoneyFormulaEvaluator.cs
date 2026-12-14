using System.Globalization;

namespace Game.Application;

/// <summary>
/// Evaluates Wanqian / JYXR battle <c>setmoney</c> arithmetic formulas such as
/// <c>100+$MONEY$*(1+($ROUND$*0.1))</c>.
/// </summary>
public static class BattleMoneyFormulaEvaluator
{
    public static int Evaluate(string? formula, int baseSilver, int round)
    {
        if (string.IsNullOrWhiteSpace(formula))
        {
            return baseSilver;
        }

        var expanded = formula
            .Replace("$MONEY$", baseSilver.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("$ROUND$", round.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

        try
        {
            var parser = new ArithmeticParser(expanded);
            var value = parser.ParseExpression();
            parser.SkipWhitespace();
            if (!parser.IsAtEnd || !double.IsFinite(value))
            {
                return baseSilver;
            }

            return Math.Max(0, (int)Math.Round(value, MidpointRounding.AwayFromZero));
        }
        catch
        {
            return baseSilver;
        }
    }

    private ref struct ArithmeticParser(string input)
    {
        private readonly ReadOnlySpan<char> _span = input.AsSpan();
        private int _pos = 0;

        public readonly bool IsAtEnd => _pos >= _span.Length;

        public void SkipWhitespace()
        {
            while (_pos < _span.Length && char.IsWhiteSpace(_span[_pos]))
            {
                _pos++;
            }
        }

        public double ParseExpression()
        {
            var left = ParseTerm();
            while (true)
            {
                SkipWhitespace();
                if (_pos < _span.Length && _span[_pos] == '+')
                {
                    _pos++;
                    left += ParseTerm();
                }
                else if (_pos < _span.Length && _span[_pos] == '-')
                {
                    _pos++;
                    left -= ParseTerm();
                }
                else
                {
                    return left;
                }
            }
        }

        private double ParseTerm()
        {
            var left = ParseFactor();
            while (true)
            {
                SkipWhitespace();
                if (_pos < _span.Length && _span[_pos] == '*')
                {
                    _pos++;
                    left *= ParseFactor();
                }
                else if (_pos < _span.Length && _span[_pos] == '/')
                {
                    _pos++;
                    var right = ParseFactor();
                    if (Math.Abs(right) <= double.Epsilon)
                    {
                        throw new DivideByZeroException();
                    }

                    left /= right;
                }
                else
                {
                    return left;
                }
            }
        }

        private double ParseFactor()
        {
            SkipWhitespace();
            if (_pos >= _span.Length)
            {
                throw new FormatException("Unexpected end of expression.");
            }

            if (_span[_pos] == '+')
            {
                _pos++;
                return ParseFactor();
            }

            if (_span[_pos] == '-')
            {
                _pos++;
                return -ParseFactor();
            }

            if (_span[_pos] == '(')
            {
                _pos++;
                var inner = ParseExpression();
                SkipWhitespace();
                if (_pos >= _span.Length || _span[_pos] != ')')
                {
                    throw new FormatException("Missing closing parenthesis.");
                }

                _pos++;
                return inner;
            }

            var start = _pos;
            var hasDot = false;
            while (_pos < _span.Length && (char.IsDigit(_span[_pos]) || (!hasDot && _span[_pos] == '.')))
            {
                if (_span[_pos] == '.')
                {
                    hasDot = true;
                }

                _pos++;
            }

            if (_pos == start)
            {
                throw new FormatException($"Unexpected character '{_span[_pos]}'.");
            }

            return double.Parse(_span[start.._pos], CultureInfo.InvariantCulture);
        }
    }
}

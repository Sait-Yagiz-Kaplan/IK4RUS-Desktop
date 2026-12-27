using System.Globalization;

namespace IK4RUS.Desktop.Launcher;

public sealed record CalculationResult(
    string Expression,
    double Value,
    string FormattedValue);

/// <summary>
/// Safe zero-eval recursive-descent arithmetic parser.
/// Evaluates only mathematical expressions (+ - * / % ^ parentheses, pi/e, and standard math functions).
/// Never invokes shell, PowerShell, or dynamic code execution.
/// </summary>
public static class SafeCalculator
{
    public static bool TryEvaluate(string? input, out CalculationResult? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(input)) return false;

        string trimmed = input.Trim();
        if (trimmed.StartsWith('='))
        {
            trimmed = trimmed[1..].Trim();
        }

        if (trimmed.Length == 0 || trimmed.Length > 120) return false;

        // Avoid treating plain single numbers or plain words without operators/functions as calculator expressions
        bool hasOperatorOrFunc = trimmed.IndexOfAny(['+', '-', '*', '/', '%', '^', '(']) >= 0;
        if (!hasOperatorOrFunc) return false;

        try
        {
            var parser = new Parser(trimmed);
            double value = parser.ParseExpression();
            if (!parser.IsAtEnd) return false;
            if (double.IsNaN(value) || double.IsInfinity(value)) return false;

            string formatted = FormatNumber(value);
            result = new CalculationResult(trimmed, value, formatted);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string FormatNumber(double value)
    {
        if (Math.Abs(value - Math.Round(value)) < 1e-10 && Math.Abs(value) < 1e15)
        {
            return Math.Round(value).ToString("N0", CultureInfo.InvariantCulture);
        }

        double rounded = Math.Round(value, 8);
        return rounded.ToString("0.########", CultureInfo.InvariantCulture);
    }

    private ref struct Parser(string text)
    {
        private readonly string _text = text;
        private int _pos = 0;

        public bool IsAtEnd
        {
            get
            {
                SkipWhitespace();
                return _pos >= _text.Length;
            }
        }

        public double ParseExpression()
        {
            double left = ParseTerm();
            while (true)
            {
                SkipWhitespace();
                if (Match('+')) left += ParseTerm();
                else if (Match('-')) left -= ParseTerm();
                else break;
            }
            return left;
        }

        private double ParseTerm()
        {
            double left = ParsePower();
            while (true)
            {
                SkipWhitespace();
                if (Match('*')) left *= ParsePower();
                else if (Match('/'))
                {
                    double right = ParsePower();
                    if (Math.Abs(right) < 1e-15) throw new DivideByZeroException();
                    left /= right;
                }
                else if (Match('%'))
                {
                    double right = ParsePower();
                    if (Math.Abs(right) < 1e-15) throw new DivideByZeroException();
                    left %= right;
                }
                else break;
            }
            return left;
        }

        private double ParsePower()
        {
            double baseVal = ParseUnary();
            SkipWhitespace();
            if (Match('^'))
            {
                double exp = ParsePower();
                return Math.Pow(baseVal, exp);
            }
            return baseVal;
        }

        private double ParseUnary()
        {
            SkipWhitespace();
            if (Match('+')) return ParseUnary();
            if (Match('-')) return -ParseUnary();
            return ParsePrimary();
        }

        private double ParsePrimary()
        {
            SkipWhitespace();
            if (_pos >= _text.Length) throw new FormatException("Unexpected end");

            if (Match('('))
            {
                double val = ParseExpression();
                SkipWhitespace();
                if (!Match(')')) throw new FormatException("Missing ')'");
                return val;
            }

            if (char.IsLetter(_text[_pos]))
            {
                int start = _pos;
                while (_pos < _text.Length && char.IsLetter(_text[_pos])) _pos++;
                string ident = _text[start.._pos].ToLowerInvariant();

                if (ident == "pi") return Math.PI;
                if (ident == "e") return Math.E;

                SkipWhitespace();
                if (!Match('(')) throw new FormatException("Unknown identifier");
                double arg = ParseExpression();
                SkipWhitespace();
                if (!Match(')')) throw new FormatException("Missing ')'");

                return ident switch
                {
                    "sqrt" => arg >= 0 ? Math.Sqrt(arg) : throw new FormatException("Negative sqrt"),
                    "abs" => Math.Abs(arg),
                    "round" => Math.Round(arg),
                    "floor" => Math.Floor(arg),
                    "ceil" => Math.Ceiling(arg),
                    "sin" => Math.Sin(arg),
                    "cos" => Math.Cos(arg),
                    "tan" => Math.Tan(arg),
                    "log" => arg > 0 ? Math.Log10(arg) : throw new FormatException("Invalid log"),
                    "ln" => arg > 0 ? Math.Log(arg) : throw new FormatException("Invalid ln"),
                    _ => throw new FormatException("Unsupported function")
                };
            }

            return ParseNumber();
        }

        private double ParseNumber()
        {
            SkipWhitespace();
            int start = _pos;
            bool hasDot = false;
            while (_pos < _text.Length)
            {
                char c = _text[_pos];
                if (char.IsDigit(c))
                {
                    _pos++;
                }
                else if (c == '.' && !hasDot)
                {
                    hasDot = true;
                    _pos++;
                }
                else break;
            }

            if (start == _pos) throw new FormatException("Expected number");
            string token = _text[start.._pos];
            if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                throw new FormatException("Invalid number");

            return value;
        }

        private void SkipWhitespace()
        {
            while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos])) _pos++;
        }

        private bool Match(char expected)
        {
            if (_pos < _text.Length && _text[_pos] == expected)
            {
                _pos++;
                return true;
            }
            return false;
        }
    }
}

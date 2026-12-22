using System.Globalization;
using System.Numerics;

// 工具只接受算式。用分数保存中间结果，避免 1 / 3 * 3 出现舍入误差。
internal static class Calculator
{
    public const int MaxLength = 120;

    public static string Calculate(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression) || expression.Length > MaxLength)
        {
            throw new FormatException($"请提供 1 到 {MaxLength} 个字符的四则运算式。");
        }

        var input = expression.Replace('×', '*').Replace('÷', '/').Replace('−', '-')
            .Replace('（', '(').Replace('）', ')');

        return new Parser(input).Parse().ToString();
    }

    // 只解析数字、括号和四则运算，不执行模型提供的代码。
    private sealed class Parser(string input)
    {
        private int position;

        public Fraction Parse()
        {
            var result = ReadSum();
            SkipSpaces();
            if (position != input.Length)
            {
                throw new FormatException("算式包含多余字符，请检查运算符和括号。");
            }

            return result;
        }

        // 每个加减项先算完乘除，从而实现“先乘除，后加减”。
        private Fraction ReadSum()
        {
            var value = ReadProduct();
            while (true)
            {
                if (Take('+'))
                {
                    value += ReadProduct();
                }
                else if (Take('-'))
                {
                    value -= ReadProduct();
                }
                else
                {
                    return value;
                }
            }
        }

        private Fraction ReadProduct()
        {
            var value = ReadFactor();
            while (true)
            {
                if (Take('*'))
                {
                    value *= ReadFactor();
                }
                else if (Take('/'))
                {
                    value /= ReadFactor();
                }
                else
                {
                    return value;
                }
            }
        }

        private Fraction ReadFactor()
        {
            if (Take('-'))
            {
                return new Fraction(-1, 1) * ReadFactor();
            }

            if (Take('+'))
            {
                return ReadFactor();
            }

            if (Take('('))
            {
                var value = ReadSum();
                if (!Take(')'))
                {
                    throw new FormatException("缺少右括号。");
                }

                return value;
            }

            int start = position;
            while (position < input.Length && char.IsAsciiDigit(input[position]))
            {
                position++;
            }

            int decimals = 0;
            if (position < input.Length && input[position] == '.')
            {
                position++;
                while (position < input.Length && char.IsAsciiDigit(input[position]))
                {
                    position++;
                    decimals++;
                }
            }

            var digits = input[start..position].Replace(".", "");
            if (digits.Length == 0)
            {
                throw new FormatException("此处需要数字或括号。");
            }

            return new Fraction(BigInteger.Parse(digits, CultureInfo.InvariantCulture), BigInteger.Pow(10, decimals));
        }

        private bool Take(char symbol)
        {
            SkipSpaces();
            if (position >= input.Length || input[position] != symbol)
            {
                return false;
            }

            position++;
            return true;
        }

        private void SkipSpaces()
        {
            while (position < input.Length && char.IsWhiteSpace(input[position]))
            {
                position++;
            }
        }
    }

    private readonly record struct Fraction(BigInteger Top, BigInteger Bottom)
    {
        public static Fraction operator +(Fraction a, Fraction b)
        {
            return new(a.Top * b.Bottom + b.Top * a.Bottom, a.Bottom * b.Bottom);
        }

        public static Fraction operator -(Fraction a, Fraction b)
        {
            return new(a.Top * b.Bottom - b.Top * a.Bottom, a.Bottom * b.Bottom);
        }

        public static Fraction operator *(Fraction a, Fraction b)
        {
            return new(a.Top * b.Top, a.Bottom * b.Bottom);
        }

        public static Fraction operator /(Fraction a, Fraction b)
        {
            if (b.Top.IsZero)
            {
                throw new DivideByZeroException("除数不能为零。");
            }

            return new(a.Top * b.Bottom, a.Bottom * b.Top);
        }

        // 能用短小数准确表示就显示小数，否则保留约分后的分数。
        public override string ToString()
        {
            var gcd = BigInteger.GreatestCommonDivisor(Top, Bottom);
            var numerator = Top / gcd * Bottom.Sign;
            var denominator = BigInteger.Abs(Bottom) / gcd;
            var scale = BigInteger.Pow(10, 12);
            if (scale % denominator != 0)
            {
                return FormattableString.Invariant($"{numerator}/{denominator}");
            }

            var scaled = BigInteger.Abs(numerator) * scale / denominator;
            var digits = scaled.ToString(CultureInfo.InvariantCulture).PadLeft(13, '0');
            var sign = numerator.Sign < 0 ? "-" : "";
            return sign + digits.Insert(digits.Length - 12, ".").TrimEnd('0').TrimEnd('.');
        }
    }
}

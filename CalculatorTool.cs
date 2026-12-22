using System.Text.Json;

// 把普通 C# 方法包装成模型认识的工具。模型只看到 Definition，执行权留在后端。
internal static class CalculatorTool
{
    public const string Name = "calculate";

    public static readonly object Definition = new
    {
        type = "function",
        function = new
        {
            name = Name,
            description = "准确计算一个四则运算式，可包含小数、负数和括号。非整除时可能返回分数。",
            parameters = new
            {
                type = "object",
                properties = new
                {
                    expression = new
                    {
                        type = "string",
                        description = "只写算式，例如 167 * 8 - 36，不带等号、单位或文字。",
                        maxLength = Calculator.MaxLength
                    }
                },
                required = new[] { "expression" },
                additionalProperties = false
            }
        }
    };

    public static Calculation Execute(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object ||
            !arguments.TryGetProperty("expression", out var value) ||
            value.ValueKind != JsonValueKind.String ||
            arguments.EnumerateObject().Count() != 1)
        {
            return new Calculation(null, null, "需要且只接受一个字符串参数 expression。");
        }

        var expression = value.GetString()!;
        try
        {
            return new Calculation(expression, Calculator.Calculate(expression), null);
        }
        catch (Exception ex) when (ex is FormatException or DivideByZeroException)
        {
            return new Calculation(null, null, ex.Message);
        }
    }
}

internal record Calculation(string? Expression, string? Result, string? Error);

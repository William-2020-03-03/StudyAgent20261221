using System.Text.Json;

internal static class CalculatorTool
{
    public static readonly AgentTool Tool = new(
        "calculate",
        "准确计算一个四则运算式，可包含小数、负数和括号。非整除时可能返回分数。",
        new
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
        },
        Execute);

    // 两种执行方式都只接受一个字符串，其他字段不会被转发给服务端。
    public static string? ReadExpression(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object ||
            !arguments.TryGetProperty("expression", out var value) ||
            value.ValueKind != JsonValueKind.String ||
            arguments.EnumerateObject().Count() != 1)
        {
            return null;
        }

        return value.GetString();
    }

    public static Calculation InvalidArguments => new(null, null, "需要且只接受一个字符串参数 expression。");

    public static Calculation Execute(JsonElement arguments)
    {
        var expression = ReadExpression(arguments);
        if (expression == null)
        {
            return InvalidArguments;
        }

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

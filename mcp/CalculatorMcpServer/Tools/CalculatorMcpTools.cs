using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ModelContextProtocol;
using ModelContextProtocol.Server;

// 两种传输共用这个工具，工具本身不依赖 HTTP 或标准输入输出。
[McpServerToolType]
public static class CalculatorMcpTools
{
    [McpServerTool(Name = "calculate", ReadOnly = true, OpenWorld = false)]
    [Description("准确计算一个四则运算式，可包含小数、负数和括号。非整除时可能返回分数。")]
    public static string Calculate(
        [Description("只写算式，例如 167 * 8 - 36，不带等号、单位或文字。")]
        [StringLength(Calculator.MaxLength, MinimumLength = 1)]
        string expression)
    {
        try
        {
            return Calculator.Calculate(expression);
        }
        catch (Exception ex) when (ex is FormatException or DivideByZeroException)
        {
            // 让客户端知道本次工具调用失败，并提供可以修正算式的提示。
            throw new McpException(ex.Message, ex);
        }
    }
}

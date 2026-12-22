using System.Globalization;
using System.Text.Json;

internal static class DateTool
{
    public static readonly AgentTool Tool = new(
        "date_math",
        "查日期和星期，前后推算天数，或计算相隔天数。只给 date 查星期，days 和 endDate 不能同时用。",
        new
        {
            type = "object",
            properties = new
            {
                date = new { type = "string", description = "起始日期，格式 yyyy-MM-dd，今天写 today。" },
                days = new { type = "integer", description = "向后加几天，向前用负数。明天为 1，昨天为 -1。" },
                endDate = new { type = "string", description = "结束日期 yyyy-MM-dd 或 today。计算结束减起始的自然日数。" }
            },
            required = new[] { "date" },
            additionalProperties = false
        },
        Execute);

    public static DateResult Execute(JsonElement arguments)
    {
        return Evaluate(arguments, DateOnly.FromDateTime(DateTime.Today));
    }

    // 将今天作为参数传进来，离线测试可以固定日期，跨年也能得到相同结果。
    internal static DateResult Evaluate(JsonElement arguments, DateOnly today)
    {
        if (arguments.ValueKind != JsonValueKind.Object ||
            !arguments.TryGetProperty("date", out var date) ||
            !TryReadDate(date, today, out var start))
        {
            return new DateResult(Error: "date 需要有效日期 yyyy-MM-dd 或 today。");
        }

        bool hasDays = arguments.TryGetProperty("days", out var days);
        bool hasEnd = arguments.TryGetProperty("endDate", out var endDate);
        int expectedCount = hasDays || hasEnd ? 2 : 1;
        if ((hasDays && hasEnd) || arguments.EnumerateObject().Count() != expectedCount)
        {
            return new DateResult(Error: "除 date 外，只能再提供 days 或 endDate 其中一个。");
        }

        var end = start;
        if (hasDays)
        {
            if (days.ValueKind != JsonValueKind.Number || !days.TryGetInt32(out int offset) ||
                offset < -start.DayNumber || offset > DateOnly.MaxValue.DayNumber - start.DayNumber)
            {
                return new DateResult(Error: "days 需要整数，结果日期的年份必须在 1 到 9999 之间。");
            }

            end = start.AddDays(offset);
        }
        else if (hasEnd && !TryReadDate(endDate, today, out end))
        {
            return new DateResult(Error: "endDate 需要有效日期 yyyy-MM-dd 或 today。");
        }

        return new DateResult(
            Start: start,
            Date: end,
            Weekday: "星期" + "日一二三四五六"[(int)end.DayOfWeek],
            WeekdayEnglish: end.DayOfWeek.ToString(),
            Days: hasDays || hasEnd ? end.DayNumber - start.DayNumber : null);
    }

    private static bool TryReadDate(JsonElement value, DateOnly today, out DateOnly date)
    {
        var text = value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;
        if (string.Equals(text, "today", StringComparison.OrdinalIgnoreCase))
        {
            date = today;
            return true;
        }

        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }
}

internal record DateResult(
    DateOnly? Start = null,
    DateOnly? Date = null,
    string? Weekday = null,
    string? WeekdayEnglish = null,
    int? Days = null,
    string? Error = null);

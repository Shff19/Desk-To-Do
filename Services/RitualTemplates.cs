namespace DeskTodoWidget.Services;

internal static class RitualTemplates
{
    internal static IReadOnlyList<string> Lines { get; } = new[]
    {
        "周一：复核 SLA。日期不会从 PM-HS 自动出现。",
        "周三：术语庭。只处理这一批，不改内置词库。",
        "周五：校准卡。没有审完的样本不要写成通过。",
        "交付当天早上：只打开一个生产工具。"
    };

    internal const string Notice = "这些模板不会自动写入待办。仪表盘仍启动现有的 DeskTodoWidget-2.21.0.exe，直到在 Windows 上重新生成它。";
}

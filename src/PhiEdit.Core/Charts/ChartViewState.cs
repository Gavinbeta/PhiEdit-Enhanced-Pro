namespace PhiEdit.Core.Charts;

/// <summary>
/// 谱面的编辑器视图状态。随谱面库条目持久化，实现"每个谱面独立记住视图设置"。
/// 各字段为可空，null 表示未记录，打开时回退到设置中的默认值。
/// </summary>
public sealed class ChartViewState
{
    /// <summary>工作区形态：双区-音符在左 / 双区-音符在右 / 单区-仅音符 / 单区-仅事件。</summary>
    public string? Workspace { get; set; }

    /// <summary>工作区后方是否显示实时预览。</summary>
    public bool? ShowPreview { get; set; }

    /// <summary>实时预览亮度（0-100）。</summary>
    public double? PreviewBrightness { get; set; }

    /// <summary>工作区后方是否显示谱面背景。</summary>
    public bool? ShowBackground { get; set; }

    /// <summary>背景亮度（0-100）。</summary>
    public double? BackgroundBrightness { get; set; }
}

namespace PhiEdit.Core.Charts;

/// <summary>工作区栏位可展示的内容。数值显式固定，避免增删项导致旧视图状态错位。</summary>
public enum WorkspaceContent
{
    /// <summary>音符编辑区。</summary>
    Notes = 0,

    /// <summary>判定线事件编辑区。</summary>
    Events = 1,

    /// <summary>实时预览区（可放左区或右区）。旧版本此处为噪域编辑区，现已完整删除。</summary>
    Preview = 2,

    /// <summary>音乐控制区。</summary>
    Music = 3,
}

/// <summary>
/// 工作区布局：双栏（左右各一种内容，不得相同）或单栏（仅一种内容）。
/// 该状态每谱面独立记忆。
/// </summary>
public sealed class WorkspaceLayout
{
    public bool IsDual { get; set; } = true;

    /// <summary>双栏左区内容。</summary>
    public WorkspaceContent Left { get; set; } = WorkspaceContent.Notes;

    /// <summary>双栏右区内容。</summary>
    public WorkspaceContent Right { get; set; } = WorkspaceContent.Events;

    /// <summary>单栏展示内容。</summary>
    public WorkspaceContent Single { get; set; } = WorkspaceContent.Notes;

    public WorkspaceLayout Clone() => new()
    {
        IsDual = IsDual,
        Left = Left,
        Right = Right,
        Single = Single,
    };

    /// <summary>把双栏左右区调整为不同内容。</summary>
    public void EnsureDistinct()
    {
        if (Left == Right)
        {
            Right = Left == WorkspaceContent.Notes
                ? WorkspaceContent.Events
                : WorkspaceContent.Notes;
        }
    }
}

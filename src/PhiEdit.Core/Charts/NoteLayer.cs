namespace PhiEdit.Core.Charts;

/// <summary>
/// 音符层：全局分组标签，与渲染位置无关。
/// 层号即列表索引，从 0 开始。噪域与音乐均已独立，不再挂在音符层上。
/// </summary>
public sealed class NoteLayer
{
    /// <summary>用户自定义显示名；为空时界面回退为"层 N"。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>该层是否参与渲染；关闭时该层音符不渲染。</summary>
    public bool Visible { get; set; } = true;
}

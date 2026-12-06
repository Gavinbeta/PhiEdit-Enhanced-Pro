namespace PhiEdit.Core.Charts;

/// <summary>
/// 音符层：全局分组标签，与渲染位置无关。
/// 层号即列表索引，从 0 开始；最后一层固定为噪域层（只容纳噪域）。
/// </summary>
public sealed class NoteLayer
{
    /// <summary>用户自定义显示名；为空时界面回退为"层 N"。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 指派的音乐引用：OtherAudio 的索引（0 起）。
    /// null 表示未指派（不播放额外音乐）；层 0 固定为主音乐，不使用该字段。
    /// </summary>
    public int? MusicIndex { get; set; }

    /// <summary>该层音乐是否静音（与打击音效静音独立）。</summary>
    public bool MuteMusic { get; set; }

    /// <summary>该层音符的皮肤打击音效是否静音（与音乐静音独立）。</summary>
    public bool MuteHitSound { get; set; }

    /// <summary>该层是否参与渲染；关闭时该层音符不渲染、音乐与音效也不播放。</summary>
    public bool Visible { get; set; } = true;

    /// <summary>是否为噪域层（固定为最后一层，只容纳噪域，不接受普通音符）。</summary>
    public bool IsNoiseLayer { get; set; }
}

namespace PhiEdit.Core.Charts;

/// <summary>
/// 音乐层：独立管理音乐指派与静音，与音符层、事件层、噪域均无关联。
/// 层 0 固定为主音乐；其余层可指派 OtherAudio 中的一首附加音乐。
/// </summary>
public sealed class MusicLayer
{
    /// <summary>用户自定义显示名；为空时界面回退为"音乐 N"。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 指派的音乐引用：OtherAudio 的索引（0 起）。
    /// null 表示未指派；层 0（主音乐）不使用该字段。
    /// </summary>
    public int? MusicIndex { get; set; }

    /// <summary>该层音乐是否静音。</summary>
    public bool MuteMusic { get; set; }

    /// <summary>
    /// 该层打击音效是否静音。为兼容 1.19～1.20 的层模型，
    /// 当前按相同索引的音符层匹配；后续若允许两层独立增删，应改为显式音符层关联。
    /// </summary>
    public bool MuteHitSound { get; set; }

    /// <summary>该层是否启用。</summary>
    public bool Visible { get; set; } = true;
}

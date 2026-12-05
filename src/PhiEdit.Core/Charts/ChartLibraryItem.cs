namespace PhiEdit.Core.Charts;

/// <summary>谱面库中条目的来源。</summary>
public enum ChartLibrarySource
{
    /// <summary>随程序分发的示例谱面。</summary>
    Builtin,
    /// <summary>用户从文件导入的谱面。</summary>
    Imported,
    /// <summary>在程序内新建并保存的谱面。</summary>
    Created,
}

/// <summary>
/// 谱面条目与源文件的关联方式。
/// </summary>
public enum ChartLinkMode
{
    /// <summary>不链接：谱面工程直接存于库内，编辑器直接修改库文件。</summary>
    None,
    /// <summary>仅链接：库内不保存工程文件，只在配置中记录源文件绝对路径。</summary>
    LinkOnly,
    /// <summary>复制并链接：库内保存工程副本，同时记录源文件绝对路径。</summary>
    CopyAndLink,
}

/// <summary>
/// 谱面库中的一条记录。谱面文件副本存放在库目录下，索引以 JSON 持久化。
/// </summary>
public sealed class ChartLibraryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>库目录内的谱面文件名（含扩展名）。仅链接模式为空。</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>谱面与源文件的关系。旧索引反序列化后为 None（不链接）。</summary>
    public ChartLinkMode LinkMode { get; set; } = ChartLinkMode.None;

    /// <summary>链接模式下源谱面文件的绝对路径。</summary>
    public string LinkedPath { get; set; } = string.Empty;

    /// <summary>软删除：不显示该谱面，但文件与配置保留。</summary>
    public bool IsSoftDeleted { get; set; }

    /// <summary>来源标识：示例谱面的源文件名 / 导入时的原始文件名，用于去重。</summary>
    public string SourceKey { get; set; } = string.Empty;

    public string Name { get; set; } = "未命名";

    public string Artist { get; set; } = string.Empty;

    public string Charter { get; set; } = string.Empty;

    public string Difficulty { get; set; } = string.Empty;

    /// <summary>库目录内的谱面背景图文件名（可选）。卡片用它作为背景。</summary>
    public string BackgroundFile { get; set; } = string.Empty;

    /// <summary>谱面歌曲时长（秒），0 表示未知。</summary>
    public double DurationSeconds { get; set; }

    public ChartLibrarySource Source { get; set; } = ChartLibrarySource.Imported;

    /// <summary>加入库的时间（本地日期时间字符串）。</summary>
    public string AddedAt { get; set; } = string.Empty;

    /// <summary>
    /// 该谱面记住的编辑器视图状态（S031 开启时随编辑修改保存）。每个谱面独立。
    /// </summary>
    public ChartViewState? ViewState { get; set; }

    /// <summary>显示用的副标题（作者 / 谱师 / 难度）。</summary>
    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Artist)) parts.Add(Artist);
            if (!string.IsNullOrWhiteSpace(Charter)) parts.Add(Charter);
            if (!string.IsNullOrWhiteSpace(Difficulty)) parts.Add(Difficulty);
            return string.Join(" · ", parts);
        }
    }
}

using PhiEdit.Core.Beats;
using System.Text.Json.Nodes;

namespace PhiEdit.Core.Charts;

/// <summary>
/// 谱面文档。承载元信息、速度表与全部判定线。
/// </summary>
public sealed class ChartDocument
{
    public string SongName { get; set; } = "Untitled";

    public string SongArtist { get; set; } = "";

    public string ChartName { get; set; } = "Default";

    /// <summary>画师，来自 META.illustration（参考 PhiEdit-Base 的字段命名）。</summary>
    public string Illustration { get; set; } = "";

    public string Difficulty { get; set; } = "";

    public string SongFilename { get; set; } = "";

    public double SongDuration { get; set; }

    /// <summary>背景音偏移（毫秒）。音乐时间 = 谱面时间 + OffsetMilliseconds / 1000。</summary>
    public double OffsetMilliseconds { get; set; }

    /// <summary>背景图资源名，来自 META.background。</summary>
    public string Background { get; set; } = "";

    /// <summary>文件格式版本，写出时使用。</summary>
    public int RpeVersion { get; set; } = 240;

    /// <summary>读入时保留的原始根节点，用于写回时原样透传未知扩展字段。</summary>
    public JsonObject? RawRoot { get; set; }

    /// <summary>全局音符层。层号即索引，从 0 开始。噪域与音乐均已独立，不在此列。</summary>
    public List<NoteLayer> NoteLayers { get; } = new()
    {
        new NoteLayer { Name = "默认", Visible = true },
    };

    /// <summary>音符层数量。</summary>
    public int NoteLayerCount => NoteLayers.Count;

    /// <summary>新增一个普通音符层，返回新层号。</summary>
    public int AddNoteLayer()
    {
        NoteLayers.Add(new NoteLayer { Name = $"层 {NoteLayers.Count}", Visible = true });
        return NoteLayers.Count - 1;
    }

    /// <summary>删除指定音符层；层 0 不可删。被删层的音符回流到层 0。</summary>
    public bool RemoveNoteLayer(int index)
    {
        if (index <= 0 || index >= NoteLayers.Count)
        {
            return false;
        }
        NoteLayers.RemoveAt(index);
        foreach (var line in Lines)
        {
            foreach (var note in line.Notes)
            {
                if (note.Layer == index)
                {
                    note.Layer = 0;
                }
                else if (note.Layer > index)
                {
                    note.Layer--;
                }
            }
        }
        return true;
    }

    /// <summary>指定音符层是否参与渲染；越界层号按不可见处理。</summary>
    public bool IsLayerVisible(int layer) =>
        layer >= 0 && layer < NoteLayers.Count && NoteLayers[layer].Visible;

    /// <summary>
    /// 校正音符层号：层号超出当前集合时自动补齐（保留层号），越界的负层号归 0。
    /// </summary>
    public void ClampNoteLayers()
    {
        var maxInNotes = Lines.SelectMany(line => line.Notes).Aggregate(0, (max, note) => Math.Max(max, note.Layer));
        while (NoteLayers.Count - 1 < maxInNotes)
        {
            AddNoteLayer();
        }
        foreach (var line in Lines)
        {
            foreach (var note in line.Notes)
            {
                note.Layer = Math.Clamp(note.Layer, 0, NoteLayers.Count - 1);
            }
        }
    }

    /// <summary>
    /// 音乐层：独立管理音乐指派与静音，与音符层/事件层/噪域无关。
    /// 默认只有层 0（主音乐）。
    /// </summary>
    public List<MusicLayer> MusicLayers { get; } = new()
    {
        new MusicLayer { Name = "主音乐", Visible = true },
    };

    public List<TempoPoint> BpmList { get; } = new()
    {
        new TempoPoint(Beat.Zero, 120),
    };

    public List<JudgeLine> Lines { get; } = new();

    /// <summary>
    /// 噪域列表（旧格式 blockAreaList 转换而来）。噪域是覆盖在音符之上的遮罩/反色区域。
    /// </summary>
    public List<NoiseArea> BlockAreas { get; } = new();

    /// <summary>旧格式噪域兼容：忽略三重反色翻转，参考 noiseAreaOptions.ignoreTripleInversion。</summary>
    public bool IgnoreTripleInversion { get; set; }

    /// <summary>文档被修改后置位，供界面提示与自动保存使用。</summary>
    public bool IsDirty { get; set; }

    public TempoMap BuildTempoMap() => new(BpmList);

    /// <summary>谱面最后一个有内容的拍。</summary>
    public double LastBeat
    {
        get
        {
            var last = 0.0;
            foreach (var line in Lines)
            {
                last = Math.Max(last, line.Time.Value);
                foreach (var note in line.Notes)
                {
                    last = Math.Max(last, note.EndBeat.Value);
                }

                foreach (var item in line.Events)
                {
                    // 旧格式用超大 endTime（如 1e9 ticks）表示事件持续到谱面末尾，
                    // 转换后是数千万拍的哨兵值，不能计入谱面长度，否则进度条与底栏数值爆炸。
                    if (item.EndBeat.Value < 100_000)
                    {
                        last = Math.Max(last, item.EndBeat.Value);
                    }
                }
            }

            return last;
        }
    }

    public JudgeLine? FindLine(int id) => Lines.FirstOrDefault(line => line.Id == id);

    /// <summary>
    /// 找出「多押」的音符：与其它音符落在同一时刻的音符集合。
    /// 原版用它来提示同时按下的音符（高亮贴图），与选中状态无关。
    /// </summary>
    public HashSet<Note> SimultaneousNotes(TempoMap? tempo = null)
    {
        var map = tempo ?? BuildTempoMap();
        var times = new Dictionary<Note, long>();
        var counts = new Dictionary<long, int>();

        foreach (var line in Lines)
        {
            foreach (var note in line.Notes)
            {
                var time = (long)Math.Round(map.SecondsAt(note.StartBeat.Value) * 1_000_000);
                times[note] = time;
                counts[time] = counts.GetValueOrDefault(time) + 1;
            }
        }

        return times.Where(pair => counts[pair.Value] > 1).Select(pair => pair.Key).ToHashSet();
    }

    public JudgeLine AddLine()
    {
        var line = new JudgeLine
        {
            Id = Lines.Count == 0 ? 0 : Lines.Max(item => item.Id) + 1,
            Number = Lines.Count,
        };
        Lines.Add(line);
        return line;
    }
}

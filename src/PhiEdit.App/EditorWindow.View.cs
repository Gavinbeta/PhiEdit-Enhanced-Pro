using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhiEdit.App.Services;
using PhiEdit.App.Views;
using PhiEdit.Core.Charts;
using PhiEdit.Core.IO;

namespace PhiEdit.App;

/// <summary>
/// EditorWindow 的视图状态逻辑：默认来自设置，可按谱面记忆并恢复（S031）。
/// </summary>
public sealed partial class EditorWindow
{
    private ChartViewState _viewState = new();

    /// <summary>加载/应用期间抑制保存，避免把加载动作当成用户修改。</summary>
    private bool _suppressViewSave;

    /// <summary>共享的谱面库（主窗口持有），用于按谱面读写视图状态。</summary>
    private ChartLibraryStore? SharedLibrary => App.LandingWindow?.SharedLibrary;

    private static readonly string[] WorkspaceOptions =
    [
        "双区-音符在左", "双区-音符在右", "单区-仅音符", "单区-仅事件",
    ];

    /// <summary>
    /// 打开谱面时初始化视图状态：S031 开且该谱面已记忆则恢复，
    /// 否则读取设置中的视图选项作为默认值（打开新谱面时的样子）。
    /// </summary>
    private void LoadViewState(string? path)
    {
        _suppressViewSave = true;
        try
        {
            var remember = SettingsStore.IsOn("editor.remember-view", true);
            var saved = remember && !string.IsNullOrWhiteSpace(path)
                ? SharedLibrary?.GetViewState(path)
                : null;

            _viewState = saved is null
                ? new ChartViewState
                {
                    Workspace = SettingsStore.Get("editor.workspace", "双区-音符在左"),
                    ShowPreview = SettingsStore.IsOn("editor.show-preview", true),
                    PreviewBrightness = SettingsStore.GetNumber("editor.preview-brightness", 50),
                    ShowBackground = SettingsStore.IsOn("editor.show-background", true),
                    BackgroundBrightness = SettingsStore.GetNumber("editor.background-brightness", 50),
                }
                : new ChartViewState
                {
                    Workspace = saved.Workspace,
                    ShowPreview = saved.ShowPreview,
                    PreviewBrightness = saved.PreviewBrightness,
                    ShowBackground = saved.ShowBackground,
                    BackgroundBrightness = saved.BackgroundBrightness,
                };

            ApplyViewState();
        }
        finally
        {
            _suppressViewSave = false;
        }
    }

    /// <summary>把视图状态应用到控件与渲染。</summary>
    private void ApplyViewState()
    {
        var workspace = _viewState.Workspace ?? "双区-音符在左";
        var workspaceIndex = Array.IndexOf(WorkspaceOptions, workspace);
        WorkspaceBox.SelectedIndex = workspaceIndex >= 0 ? workspaceIndex : 0;

        ShowPreviewToggle.IsChecked = _viewState.ShowPreview ?? true;
        PreviewBrightnessSlider.Value = _viewState.PreviewBrightness ?? 50;
        ShowBackgroundToggle.IsChecked = _viewState.ShowBackground ?? true;
        BackgroundBrightnessSlider.Value = _viewState.BackgroundBrightness ?? 50;

        ApplyViewRendering();
    }

    /// <summary>把视图状态应用到实际渲染（预览显隐与亮度）。</summary>
    private void ApplyViewRendering()
    {
        // 层级：黑底 → 背景层 → 预览层 → 编辑画布。三层开关互不干扰。
        // 预览层：只渲染音符/判定线，不画背景图（背景由独立层负责）。
        var showPreview = _viewState.ShowPreview ?? true;
        EmbeddedPreview.Visibility = showPreview ? Visibility.Visible : Visibility.Collapsed;
        // 关闭预览时停止渲染，避免时钟推进仍触发采样/绘制。
        EmbeddedPreview.RenderingEnabled = showPreview;
        EmbeddedPreview.Options.BackgroundBrightness = 0;
        // 预览亮度：只调预览内容不透明度，不影响下方背景层。
        EmbeddedPreview.Options.ContentOpacity = Math.Clamp((_viewState.PreviewBrightness ?? 50) / 100.0, 0, 1);

        // 背景层：独立显隐与亮度，不受预览开关影响。
        var showBackground = _viewState.ShowBackground ?? true;
        ChartBackgroundPreview.Visibility = showBackground ? Visibility.Visible : Visibility.Collapsed;
        ChartBackgroundPreview.RenderingEnabled = showBackground;
        var backgroundBrightness = Math.Clamp((_viewState.BackgroundBrightness ?? 50) / 100.0, 0, 1);
        ChartBackgroundPreview.Options.BackgroundBrightness = backgroundBrightness;
    }

    /// <summary>若 S031 开启，把当前视图状态写入谱面库配置（与谱面绑定）。</summary>
    private void SaveViewStateIfNeeded()
    {
        if (_suppressViewSave || string.IsNullOrWhiteSpace(_currentFilePath))
        {
            return;
        }
        if (!SettingsStore.IsOn("editor.remember-view", true))
        {
            return;
        }
        SharedLibrary?.SaveViewState(_currentFilePath, new ChartViewState
        {
            Workspace = _viewState.Workspace,
            ShowPreview = _viewState.ShowPreview,
            PreviewBrightness = _viewState.PreviewBrightness,
            ShowBackground = _viewState.ShowBackground,
            BackgroundBrightness = _viewState.BackgroundBrightness,
        });
    }

    private void OnWorkspaceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WorkspaceBox.SelectedIndex < 0 || WorkspaceBox.SelectedIndex >= WorkspaceOptions.Length)
        {
            return;
        }
        _viewState.Workspace = WorkspaceOptions[WorkspaceBox.SelectedIndex];
        if (!_suppressViewSave)
        {
            SaveViewStateIfNeeded();
        }
    }

    private void OnShowPreviewToggled(object sender, RoutedEventArgs e)
    {
        _viewState.ShowPreview = ShowPreviewToggle.IsChecked == true;
        if (_suppressViewSave)
        {
            return;
        }
        ApplyViewRendering();
        SaveViewStateIfNeeded();
    }

    private void OnPreviewBrightnessChanged(object sender, RoutedEventArgs e)
    {
        _viewState.PreviewBrightness = PreviewBrightnessSlider.Value;
        if (_suppressViewSave)
        {
            return;
        }
        ApplyViewRendering();
        SaveViewStateIfNeeded();
    }

    private void OnShowBackgroundToggled(object sender, RoutedEventArgs e)
    {
        _viewState.ShowBackground = ShowBackgroundToggle.IsChecked == true;
        if (_suppressViewSave)
        {
            return;
        }
        ApplyViewRendering();
        SaveViewStateIfNeeded();
    }

    private void OnBackgroundBrightnessChanged(object sender, RoutedEventArgs e)
    {
        _viewState.BackgroundBrightness = BackgroundBrightnessSlider.Value;
        if (_suppressViewSave)
        {
            return;
        }
        ApplyViewRendering();
        SaveViewStateIfNeeded();
    }
    /// <summary>打开音符层管理弹窗（工具页入口）。</summary>
    private async void OnNoteLayersClick(object sender, RoutedEventArgs e)
    {
        var musicNames = new List<string>();
        if (!string.IsNullOrWhiteSpace(_currentFilePath) &&
            Path.GetExtension(_currentFilePath).Equals(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(_currentFilePath))
        {
            try
            {
                var project = ProjectStore.Open(_currentFilePath);
                musicNames = project.Manifest.OtherAudio
                    .Select(track => string.IsNullOrWhiteSpace(track.Name) ? "其他音乐" : track.Name)
                    .ToList();
            }
            catch
            {
                // 工程读取失败时仍可编辑层，只是音乐列表为空。
            }
        }

        var dialog = NoteLayerDialog.Create(_session.Document, musicNames, layers =>
        {
            _session.Document.NoteLayers.Clear();
            foreach (var layer in layers)
            {
                _session.Document.NoteLayers.Add(layer);
            }
            _session.Document.ClampNoteLayers();
            _session.Document.IsDirty = true;
            EmbeddedPreview.Invalidate();
            EditorCanvas.Invalidate();
        });
        dialog.XamlRoot = RootLayout.XamlRoot;
        await dialog.ShowAsync();
    }

    /// <summary>把当前谱面元数据填充到文件页顶栏文本框。</summary>
    public void RefreshRibbonInfo()
    {
        _suppressRibbonInfo = true;
        try
        {
            RibbonNameBox.Text = _session.Document.SongName;
            RibbonComposerBox.Text = _session.Document.SongArtist;
            RibbonCharterBox.Text = _session.Document.ChartName;
            RibbonIllustratorBox.Text = _session.Document.Illustration;
            RibbonDifficultyBox.Text = _session.Document.Difficulty;
        }
        finally
        {
            _suppressRibbonInfo = false;
        }
    }

    private bool _suppressRibbonInfo;

    /// <summary>顶栏文本框修改后写回谱面文档。</summary>
    private void OnRibbonInfoChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressRibbonInfo)
        {
            return;
        }
        var document = _session.Document;
        document.SongName = RibbonNameBox.Text.Trim();
        document.SongArtist = RibbonComposerBox.Text.Trim();
        document.ChartName = RibbonCharterBox.Text.Trim();
        document.Illustration = RibbonIllustratorBox.Text.Trim();
        document.Difficulty = RibbonDifficultyBox.Text.Trim();
        document.IsDirty = true;
        UpdateWindowTitle();
    }

}

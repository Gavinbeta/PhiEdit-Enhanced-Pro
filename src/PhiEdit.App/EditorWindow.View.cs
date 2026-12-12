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

    private static readonly string[] WorkspaceModes = ["双栏", "单栏"];
    private static readonly string[] WorkspaceContents = ["音符", "判定线事件", "噪域", "音乐"];

    private static WorkspaceContent ParseContent(string? value, WorkspaceContent fallback) =>
        Array.IndexOf(WorkspaceContents, value ?? string.Empty) is var index && index >= 0
            ? (WorkspaceContent)index
            : fallback;

    private static string ContentName(WorkspaceContent content) =>
        WorkspaceContents[(int)content];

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
                    Layout = new WorkspaceLayout
                    {
                        IsDual = SettingsStore.Get("editor.workspace", "双栏") == "双栏",
                        Left = ParseContent(SettingsStore.Get("editor.workspace.left", "音符"), WorkspaceContent.Notes),
                        Right = ParseContent(SettingsStore.Get("editor.workspace.right", "判定线事件"), WorkspaceContent.Events),
                        Single = ParseContent(SettingsStore.Get("editor.workspace.single", "音符"), WorkspaceContent.Notes),
                    },
                    ShowPreview = SettingsStore.IsOn("editor.show-preview", true),
                    PreviewBrightness = SettingsStore.GetNumber("editor.preview-brightness", 50),
                    ShowBackground = SettingsStore.IsOn("editor.show-background", true),
                    BackgroundBrightness = SettingsStore.GetNumber("editor.background-brightness", 50),
                }
                : new ChartViewState
                {
                    Layout = saved.Layout?.Clone(),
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
        var layout = _viewState.Layout ??= new WorkspaceLayout();
        layout.EnsureDistinct();
        WorkspaceModeBox.SelectedIndex = layout.IsDual ? 0 : 1;
        WorkspaceLeftBox.SelectedIndex = (int)layout.Left;
        WorkspaceRightBox.SelectedIndex = (int)layout.Right;
        WorkspaceSingleBox.SelectedIndex = (int)layout.Single;
        ApplyWorkspaceVisibility();

        ShowPreviewToggle.IsChecked = _viewState.ShowPreview ?? true;
        PreviewBrightnessSlider.Value = _viewState.PreviewBrightness ?? 50;
        ShowBackgroundToggle.IsChecked = _viewState.ShowBackground ?? true;
        BackgroundBrightnessSlider.Value = _viewState.BackgroundBrightness ?? 50;

        ApplyViewRendering();
    }

    /// <summary>把视图状态应用到实际渲染（预览显隐与亮度）。</summary>
    private void ApplyViewRendering()
    {
        // 工作区布局：单栏时隐藏中央分隔条，画布按 Single 内容全宽绘制。
        var layout = _viewState.Layout ?? new WorkspaceLayout();
        EditorCanvas.Workspace = layout.Clone();
        EditorSplitter.Visibility = layout.IsDual ? Visibility.Visible : Visibility.Collapsed;

        // 实时预览是否作为工作区栏位：是则后方两层预览关闭、画布全黑，预览改由栏位画布呈现。
        var previewColumn = layout.IsDual
            ? (layout.Left == WorkspaceContent.Preview ? 0 : layout.Right == WorkspaceContent.Preview ? 1 : -1)
            : (layout.Single == WorkspaceContent.Preview ? 0 : -1);
        var previewAsColumn = previewColumn >= 0;

        // 后方两层预览：仅在没有把预览放栏位时按开关显示。
        var showPreview = !previewAsColumn && (_viewState.ShowPreview ?? true);
        EmbeddedPreview.Visibility = showPreview ? Visibility.Visible : Visibility.Collapsed;
        EmbeddedPreview.RenderingEnabled = showPreview;
        EmbeddedPreview.Options.BackgroundBrightness = 0;
        EmbeddedPreview.Options.ContentOpacity = Math.Clamp((_viewState.PreviewBrightness ?? 50) / 100.0, 0, 1);

        var showBackground = !previewAsColumn && (_viewState.ShowBackground ?? true);
        ChartBackgroundPreview.Visibility = showBackground ? Visibility.Visible : Visibility.Collapsed;
        ChartBackgroundPreview.RenderingEnabled = showBackground;
        var backgroundBrightness = Math.Clamp((_viewState.BackgroundBrightness ?? 50) / 100.0, 0, 1);
        ChartBackgroundPreview.Options.BackgroundBrightness = backgroundBrightness;

        // 编辑画布：预览占栏位时用不透明黑底，避免网格透出遮住预览；否则维持半透明叠加。
        EditorCanvas.TransparentBackground = !previewAsColumn;

        // 工作区预览栏位定位与亮度：亮度由"背景亮度"设置控制。
        if (previewAsColumn)
        {
            var total = Math.Max(1, EditorArea.ActualWidth);
            var split = total * EditorCanvas.SplitRatio;
            const double gutter = 6;
            double left, width;
            if (!layout.IsDual)
            {
                left = 0;
                width = total;
            }
            else if (previewColumn == 0)
            {
                left = 0;
                width = Math.Max(80, split - gutter / 2);
            }
            else
            {
                left = Math.Min(total - 80, split + gutter / 2);
                width = Math.Max(80, total - left);
            }
            WorkspacePreview.Margin = new Thickness(left, 0, 0, 0);
            WorkspacePreview.Width = width;
            WorkspacePreview.HorizontalAlignment = HorizontalAlignment.Left;
            WorkspacePreview.Visibility = Visibility.Visible;
            WorkspacePreview.RenderingEnabled = true;
            WorkspacePreview.Options.BackgroundBrightness = backgroundBrightness;
            WorkspacePreview.Options.ContentOpacity = 1;
        }
        else
        {
            WorkspacePreview.Visibility = Visibility.Collapsed;
            WorkspacePreview.RenderingEnabled = false;
        }
        EditorCanvas.Invalidate();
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
            Layout = _viewState.Layout?.Clone(),
            ShowPreview = _viewState.ShowPreview,
            PreviewBrightness = _viewState.PreviewBrightness,
            ShowBackground = _viewState.ShowBackground,
            BackgroundBrightness = _viewState.BackgroundBrightness,
        });
    }

    private void ApplyWorkspaceVisibility()
    {
        var dual = WorkspaceModeBox.SelectedIndex == 0;
        WorkspaceLeftGroup.Visibility = dual ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceRightGroup.Visibility = dual ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceSingleGroup.Visibility = dual ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnWorkspaceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressViewSave || _viewState.Layout is null)
        {
            return;
        }
        var layout = _viewState.Layout;
        layout.IsDual = WorkspaceModeBox.SelectedIndex == 0;
        ApplyWorkspaceVisibility();
        ApplyViewRendering();
        SaveViewStateIfNeeded();
    }

    private void OnWorkspaceLeftChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressViewSave || _viewState.Layout is null || WorkspaceLeftBox.SelectedIndex < 0)
        {
            return;
        }
        _viewState.Layout.Left = (WorkspaceContent)WorkspaceLeftBox.SelectedIndex;
        if (_viewState.Layout.Left == _viewState.Layout.Right)
        {
            _viewState.Layout.Right = _viewState.Layout.Left == WorkspaceContent.Notes
                ? WorkspaceContent.Events
                : WorkspaceContent.Notes;
            WorkspaceRightBox.SelectedIndex = (int)_viewState.Layout.Right;
        }
        ApplyViewRendering();
        SaveViewStateIfNeeded();
    }

    private void OnWorkspaceRightChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressViewSave || _viewState.Layout is null || WorkspaceRightBox.SelectedIndex < 0)
        {
            return;
        }
        _viewState.Layout.Right = (WorkspaceContent)WorkspaceRightBox.SelectedIndex;
        if (_viewState.Layout.Left == _viewState.Layout.Right)
        {
            _viewState.Layout.Left = _viewState.Layout.Right == WorkspaceContent.Notes
                ? WorkspaceContent.Events
                : WorkspaceContent.Notes;
            WorkspaceLeftBox.SelectedIndex = (int)_viewState.Layout.Left;
        }
        ApplyViewRendering();
        SaveViewStateIfNeeded();
    }

    private void OnWorkspaceSingleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressViewSave || _viewState.Layout is null || WorkspaceSingleBox.SelectedIndex < 0)
        {
            return;
        }
        _viewState.Layout.Single = (WorkspaceContent)WorkspaceSingleBox.SelectedIndex;
        ApplyViewRendering();
        SaveViewStateIfNeeded();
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
    /// <summary>读取当前会话已加载的 OtherAudio，避免弹窗重新同步解析整个工程包。</summary>
    private List<string> ReadOtherAudioNames() =>
        _session.OtherAudio
            .Select(track => string.IsNullOrWhiteSpace(track.Name) ? "其他音乐" : track.Name)
            .ToList();

    /// <summary>打开音符层管理弹窗：只管层的命名、增删与显隐。</summary>
    private async void OnNoteLayersClick(object sender, RoutedEventArgs e)
    {
        var dialog = NoteLayerDialog.Create(_session.Document, layers =>
        {
            _editor.ReplaceNoteLayers(layers);
            RefreshNoteLayerSelector();
            _session.NotifyChanged();
            EmbeddedPreview.Invalidate();
            EditorCanvas.Invalidate();
            _previewWindow?.MarkSceneDirty();
            _ = _previewWindow?.ReloadAudioAsync();
        });
        dialog.XamlRoot = RootLayout.XamlRoot;
        await dialog.ShowAsync();
    }

    /// <summary>打开音乐层管理弹窗：独立于音符层与事件层。</summary>
    private async void OnMusicLayersClick(object sender, RoutedEventArgs e)
    {
        var dialog = MusicLayerDialog.Create(_session.Document, ReadOtherAudioNames(), layers =>
        {
            _editor.ReplaceMusicLayers(layers);
            _session.NotifyChanged();
            EmbeddedPreview.Invalidate();
            EditorCanvas.Invalidate();
            _ = _previewWindow?.ReloadAudioAsync();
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

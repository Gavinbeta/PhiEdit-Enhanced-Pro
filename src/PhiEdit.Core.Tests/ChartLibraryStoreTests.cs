using PhiEdit.Core.Charts;
using Xunit;

namespace PhiEdit.Core.Tests;

public sealed class ChartLibraryStoreTests
{
    [Fact]
    public void Load_EmptyLibrary_HasNoItems()
    {
        var root = Path.Combine(Path.GetTempPath(), "phiedit-lib-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ChartLibraryStore(root);
            store.Load();
            Assert.Empty(store.Items);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void EnsureSeeded_CopiesBuiltinChartsOnce()
    {
        var root = Path.Combine(Path.GetTempPath(), "phiedit-lib-test-" + Guid.NewGuid().ToString("N"));
        var builtin = Path.Combine(Path.GetTempPath(), "phiedit-builtin-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(builtin);
            File.WriteAllText(Path.Combine(builtin, "demo.json"), """
                { "formatVersion": 3, "META": { "name": "示例曲" }, "judgeLineList": [] }
                """);

            var store = new ChartLibraryStore(root);
            store.Load();
            Assert.Equal(1, store.EnsureSeeded(builtin));
            Assert.Single(store.Items);
            var item = store.Items[0];
            Assert.Equal(ChartLibrarySource.Builtin, item.Source);
            Assert.True(File.Exists(store.GetPath(item)));

            // 再次调用不应重复登记。
            Assert.Equal(0, store.EnsureSeeded(builtin));
            Assert.Single(store.Items);

            // 重新加载后条目仍在（持久化生效）。
            var reloaded = new ChartLibraryStore(root);
            reloaded.Load();
            Assert.Single(reloaded.Items);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(builtin, recursive: true);
        }
    }

    [Fact]
    public void Load_TamperedIndexPaths_AreRemovedWithoutDeletingOutsideFiles()
    {
        var parent = Path.Combine(Path.GetTempPath(), "phiedit-lib-safe-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(parent, "library");
        var outside = Path.Combine(parent, "outside.pezp");
        Directory.CreateDirectory(root);
        File.WriteAllText(outside, "keep");
        try
        {
            File.WriteAllText(Path.Combine(root, "Index.json"), """
                [
                  { "Id": "bad", "FileName": "../outside.pezp", "BackgroundFile": "../outside.pezp" },
                  { "Id": "absolute", "FileName": "/tmp/outside.pezp" }
                ]
                """);

            var store = new ChartLibraryStore(root);
            store.Load();

            Assert.Empty(store.Items);
            Assert.True(File.Exists(outside));
            Assert.Equal("keep", File.ReadAllText(outside));
            Assert.Throws<InvalidDataException>(() => store.GetPath(new ChartLibraryItem { FileName = "../outside.pezp" }));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public void Import_RegistersChartAndExportCopiesIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "phiedit-lib-test-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(Path.GetTempPath(), "phiedit-src-" + Guid.NewGuid().ToString("N") + ".json");
        var target = Path.Combine(Path.GetTempPath(), "phiedit-out-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(source, """
                { "formatVersion": 3, "META": { "name": "导入曲" }, "judgeLineList": [] }
                """);

            var store = new ChartLibraryStore(root);
            store.Load();
            var item = store.Import(source);
            Assert.Equal(ChartLibrarySource.Imported, item.Source);
            Assert.Single(store.Items);

            // 导入的裸 JSON 已被包装成 .pezp 工程，导出的是工程文件。
            Assert.EndsWith(PhiEdit.Core.IO.ProjectStore.Extension, item.FileName);
            store.Export(item, target);
            Assert.True(File.Exists(target));
            var project = PhiEdit.Core.IO.ProjectStore.Open(target);
            Assert.Contains("导入曲", project.ChartJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            File.Delete(source);
            File.Delete(target);
        }
    }
    [Fact]
    public void Import_ProjectWithCopyAndLink_RecordsLinkAndCopiesFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "phiedit-lib-link-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(Path.GetTempPath(), "phiedit-src-" + Guid.NewGuid().ToString("N") + ".pezp");
        try
        {
            var project = PhiEdit.Core.IO.ProjectStore.CreateFromChart(
                """{ "formatVersion": 3, "META": { "name": "链接曲" }, "judgeLineList": [] }""",
                new PhiEdit.Core.IO.ProjectStore.Manifest { Name = "链接曲" });
            PhiEdit.Core.IO.ProjectStore.Save(source, project);

            var store = new ChartLibraryStore(root);
            store.Load();
            var item = store.Import(source, "复制一份到谱面库存储并链接");

            Assert.Equal(ChartLinkMode.CopyAndLink, item.LinkMode);
            Assert.Equal(Path.GetFullPath(source), item.LinkedPath);
            Assert.True(File.Exists(store.GetPath(item)));
            Assert.NotEqual(Path.GetFullPath(source), store.GetPath(item));

            var linkOnly = store.Import(source, "仅链接到该谱面");
            Assert.Equal(ChartLinkMode.LinkOnly, linkOnly.LinkMode);
            Assert.Equal(Path.GetFullPath(source), store.GetPath(linkOnly));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            File.Delete(source);
        }
    }

    [Fact]
    public void SaveViewState_PersistsPerChartAcrossReload()
    {
        var root = Path.Combine(Path.GetTempPath(), "phiedit-lib-view-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(Path.GetTempPath(), "phiedit-src-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(source, """{ "formatVersion": 3, "META": { "name": "视图测试" }, "judgeLineList": [] }""");
            var store = new ChartLibraryStore(root);
            store.Load();
            var item = store.Import(source);
            var sourcePath = store.GetPath(item);

            store.SaveViewState(sourcePath, new ChartViewState
            {
                Layout = new WorkspaceLayout { IsDual = false, Single = WorkspaceContent.Notes },
                ShowPreview = false,
                PreviewBrightness = 33,
                ShowBackground = true,
                BackgroundBrightness = 77,
            });

            var reloaded = new ChartLibraryStore(root);
            reloaded.Load();
            var state = reloaded.GetViewState(sourcePath);
            Assert.NotNull(state);
            Assert.NotNull(state!.Layout);
            Assert.False(state.Layout!.IsDual);
            Assert.Equal(WorkspaceContent.Notes, state.Layout.Single);
            Assert.False(state.ShowPreview);
            Assert.Equal(33, state.PreviewBrightness);
            Assert.Equal(77, state.BackgroundBrightness);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            File.Delete(source);
        }
    }

}

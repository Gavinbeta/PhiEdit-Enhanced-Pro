using System.IO.Compression;
using System.Text;
using PhiEdit.Core.IO;
using Xunit;

namespace PhiEdit.Core.Tests;

public class ProjectStoreTests
{
    [Fact]
    public void Save_And_Open_PreservesManifestChartAndAssets()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "pezp-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var project = new ProjectStore.Project
            {
                Manifest = new ProjectStore.Manifest
                {
                    Name = "测试谱面",
                    Artist = "作曲者",
                    Charter = "谱师",
                    Difficulty = "IN 13",
                    MainAudio = "audio/main.mp3",
                    Cover = "cover.png",
                    OtherAudio = { "audio/other/1.mp3" },
                    Skins = { "skin/default" },
                },
                ChartJson = "{\"RpeVersion\":240}",
            };
            project.Assets.Add("audio/main.mp3", new byte[] { 1, 2, 3 });
            project.Assets.Add("audio/other/1.mp3", new byte[] { 4, 5 });
            project.Assets.Add("cover.png", new byte[] { 6 });
            project.Assets.Add("skin/default/image.png", new byte[] { 7, 8 });

            var path = Path.Combine(tempDir, "project.pezp");
            ProjectStore.Save(path, project);
            var opened = ProjectStore.Open(path);

            Assert.Equal("测试谱面", opened.Manifest.Name);
            Assert.Equal("audio/main.mp3", opened.Manifest.MainAudio);
            Assert.Single(opened.Manifest.OtherAudio);
            Assert.Equal("{\"RpeVersion\":240}", opened.ChartJson);
            Assert.NotNull(opened.Assets.Resolve("audio/main.mp3"));
            Assert.Equal(new byte[] { 1, 2, 3 }, opened.Assets.Resolve("audio/main.mp3"));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FromPez_Then_ToPez_RoundTripPreservesInfo()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "pezp-round-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var pezPath = Path.Combine(tempDir, "chart.pez");
            using (var stream = File.Create(pezPath))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                Write(zip, "info.txt", "Name: 原谱面\nComposer: 作曲\nCharter: 谱师\nLevel: 12\nSong: song.mp3\nPicture: bg.png\nChart: chart.json");
                Write(zip, "chart.json", "{\"RpeVersion\":240}");
                Write(zip, "song.mp3", new byte[] { 1, 2, 3 });
                Write(zip, "bg.png", new byte[] { 4, 5 });
            }

            var projectPath = Path.Combine(tempDir, "project.pezp");
            ProjectStore.FromPez(pezPath, projectPath);
            var project = ProjectStore.Open(projectPath);
            Assert.Equal("原谱面", project.Manifest.Name);
            Assert.Equal("song.mp3", project.Manifest.MainAudio);

            var outPez = Path.Combine(tempDir, "out.pez");
            ProjectStore.ToPez(projectPath, outPez);
            var assets = ChartAssetStore.FromZip(File.ReadAllBytes(outPez));
            var info = assets.ReadInfo();
            Assert.Equal("原谱面", info["Name"]);
            Assert.Equal("song.mp3", info["Song"]);
            Assert.NotNull(assets.Resolve("song.mp3"));
            Assert.NotNull(assets.Resolve("bg.png"));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void Write(ZipArchive zip, string name, string text) =>
        Write(zip, name, Encoding.UTF8.GetBytes(text));

    private static void Write(ZipArchive zip, string name, byte[] bytes)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var target = entry.Open();
        target.Write(bytes, 0, bytes.Length);
    }
}

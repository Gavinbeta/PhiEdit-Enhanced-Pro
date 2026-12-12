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
                    UseSkin = true,
                    UseOtherAudio = true,
                    Skins = { "skin/default" },
                },
                ChartJson = "{\"RpeVersion\":240}",
            };
            project.Manifest.OtherAudio.Add(new ProjectStore.AudioTrack
            {
                Name = "audio/other/1.mp3",
                OffsetMilliseconds = 1250,
                Volume = 0.8,
            });
            project.Assets.Add("audio/main.mp3", new byte[] { 1, 2, 3 });
            project.Assets.Add("audio/other/1.mp3", new byte[] { 4, 5 });
            project.Assets.Add("cover.png", new byte[] { 6 });
            project.Assets.Add("skin/default/image.png", new byte[] { 7, 8 });

            var path = Path.Combine(tempDir, "project.pezp");
            ProjectStore.Save(path, project);
            var opened = ProjectStore.Open(path);

            Assert.Equal("测试谱面", opened.Manifest.Name);
            Assert.Equal("audio/main.mp3", opened.Manifest.MainAudio);
            Assert.True(opened.Manifest.UseSkin);
            Assert.True(opened.Manifest.UseOtherAudio);
            var track = Assert.Single(opened.Manifest.OtherAudio);
            Assert.Equal(1250, track.OffsetMilliseconds);
            Assert.Equal(0.8, track.Volume);
            Assert.Equal("{\"RpeVersion\":240}", opened.ChartJson);
            Assert.NotNull(opened.Assets.Resolve("audio/main.mp3"));
            Assert.Equal(new byte[] { 1, 2, 3 }, opened.Assets.Resolve("audio/main.mp3"));
            Assert.NotEmpty(opened.Manifest.Hashes);
            Assert.Contains("chart.json", opened.Manifest.Hashes.Keys);
            Assert.Empty(ProjectStore.VerifyHashes(opened));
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

    [Fact]
    public void Validator_ReportsHashAndAudioProblemsWithLocation()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "pezp-validate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "project.pezp");
            var project = new ProjectStore.Project
            {
                ChartJson = "{}",
                Manifest = new ProjectStore.Manifest
                {
                    UseOtherAudio = true,
                    OtherAudio =
                    {
                        new ProjectStore.AudioTrack { Name = "audio/other/1.mp3" },
                    },
                },
            };
            project.Assets.Add("audio/main.mp3", new byte[] { 1, 2, 3 });
            project.Assets.Add("audio/other/1.mp3", new byte[] { 4, 5 });
            ProjectStore.Save(path, project);

            Assert.Empty(PhiEdit.Core.IO.ProjectValidator.Validate(path));

            // 篡改包内主音频：哈希问题应指向具体文件名。
            using (var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("audio/main.mp3")!;
                entry.Delete();
                var replaced = zip.CreateEntry("audio/main.mp3");
                using var writer = replaced.Open();
                writer.Write(new byte[] { 9, 9, 9 });
            }

            var problems = PhiEdit.Core.IO.ProjectValidator.Validate(path);
            Assert.Contains(problems, p => p.Contains("audio/main.mp3"));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void VerifyHashes_DetectsModifiedAsset()
    {
        var project = new ProjectStore.Project
        {
            ChartJson = "{}",
        };
        project.Assets.Add("audio/main.mp3", new byte[] { 1, 2, 3 });
        var bytes = ProjectStore.ToBytes(project);
        var opened = ProjectStore.Open(bytes);
        Assert.Empty(ProjectStore.VerifyHashes(opened));

        // 篡改包内资源后哈希校验应报错。
        opened.Assets.Add("audio/main.mp3", new byte[] { 9, 9, 9 });
        Assert.Contains("audio/main.mp3", ProjectStore.VerifyHashes(opened));
    }

    [Fact]
    public void Open_UsesInfoManifestAndToleratesUnknownFields()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "pezp-info-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "project.pezp");
            using (var stream = File.Create(path))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                // 清单里含未知字段与缺失字段，读取应不受影响。
                Write(zip, ProjectStore.ManifestName,
                    "{\"Name\":\"字段兼容\",\"UnknownField\":123,\"UseSkin\":true}");
                Write(zip, ProjectStore.ChartName, "{}");
            }

            var file = File.ReadAllBytes(path);
            var project = ProjectStore.Open(file);
            Assert.Equal("字段兼容", project.Manifest.Name);
            Assert.True(project.Manifest.UseSkin);
            Assert.False(project.Manifest.UseOtherAudio);
            Assert.Empty(project.Manifest.OtherAudio);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Open_MigratesLegacyNoteLayerMusicSettingsWithoutLoss()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, ProjectStore.ManifestName, """
                {
                  "Version": 2,
                  "Name": "旧工程",
                  "NoteLayers": [
                    { "Name": "主层", "Visible": true },
                    { "Name": "附加层", "Visible": false, "MusicIndex": 0, "MuteMusic": true, "MuteHitSound": true },
                    { "Name": "噪域", "Visible": true, "IsNoiseLayer": true }
                  ]
                }
                """);
            Write(zip, ProjectStore.ChartName, "{}");
        }

        var project = ProjectStore.Open(stream.ToArray());

        Assert.Equal(ProjectStore.ManifestVersion, project.Manifest.Version);
        Assert.Equal(new[] { "主层", "附加层" }, project.Manifest.NoteLayers.Select(layer => layer.Name));
        Assert.False(project.Manifest.NoteLayers[1].Visible);
        Assert.Equal(2, project.Manifest.MusicLayers.Count);
        Assert.Null(project.Manifest.MusicLayers[0].MusicIndex);
        Assert.Equal(0, project.Manifest.MusicLayers[1].MusicIndex);
        Assert.True(project.Manifest.MusicLayers[1].MuteMusic);
        Assert.True(project.Manifest.MusicLayers[1].MuteHitSound);
        Assert.False(project.Manifest.MusicLayers[1].Visible);

        var reopened = ProjectStore.Open(ProjectStore.ToBytes(project));
        Assert.Equal(2, reopened.Manifest.NoteLayers.Count);
        Assert.Equal(2, reopened.Manifest.MusicLayers.Count);
        Assert.True(reopened.Manifest.MusicLayers[1].MuteHitSound);
    }

    [Fact]
    public void Open_RejectsExcessiveCompressionRatio()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, ProjectStore.ManifestName, "{}");
            Write(zip, ProjectStore.ChartName, "{}");
            Write(zip, "bomb.bin", new byte[2 * 1024 * 1024]);
        }

        Assert.Throws<InvalidDataException>(() => ProjectStore.Open(stream.ToArray()));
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

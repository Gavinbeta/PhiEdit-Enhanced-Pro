using PhiEdit.Core.Skins;

namespace PhiEdit.Core.IO;

/// <summary>
/// .pezp 工程校验：在主界面打开工程前检查完整性，
/// 返回"什么问题、哪的问题"的详细信息，供用户决定取消或忽略继续。
/// </summary>
public static class ProjectValidator
{
    /// <summary>校验工程文件；没有问题返回空列表。</summary>
    public static IReadOnlyList<string> Validate(string path)
    {
        var problems = new List<string>();
        try
        {
            var project = ProjectStore.Open(path);

            // 1. 文件哈希：逐个列出损坏的文件名。
            var broken = ProjectStore.VerifyHashes(project);
            if (broken.Count > 0)
            {
                problems.Add($"文件校验失败（内容被修改或损坏）：{string.Join("、", broken.Take(5))}");
            }

            // 2. 其他音频：启用时核对清单数量与包内文件数量。
            if (project.Manifest.UseOtherAudio)
            {
                var actual = project.Assets.Names.Count(name =>
                    name.StartsWith("audio/other/", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith('/'));
                if (actual != project.Manifest.OtherAudio.Count)
                {
                    problems.Add($"其他音频数量不符：清单记录 {project.Manifest.OtherAudio.Count} 段，包内实际 {actual} 段");
                }
            }

            // 3. 材质包：启用时必须存在合法包。
            if (project.Manifest.UseSkin && !HasValidSkin(project))
            {
                problems.Add("材质包启用失败：工程标记启用材质包，但 skin/ 下没有合法的资源包，将改用设置中的材质包");
            }
        }
        catch (Exception exception)
        {
            problems.Add($"工程清单读取失败：{exception.Message}");
        }
        return problems;
    }

    private static bool HasValidSkin(ProjectStore.Project project)
    {
        var names = project.Manifest.Skins
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToList();
        if (names.Count == 0)
        {
            names = project.Assets.Names
                .Where(name => name.StartsWith("skin/", StringComparison.OrdinalIgnoreCase) &&
                               !name.EndsWith('/'))
                .ToList();
        }
        foreach (var name in names)
        {
            var bytes = project.Assets.Resolve(name);
            if (bytes is null)
            {
                continue;
            }
            try
            {
                NoteSkin.FromZip(bytes, $"validate-{Path.GetFileName(name)}");
                return true;
            }
            catch
            {
                // 尝试下一个候选。
            }
        }
        return false;
    }
}

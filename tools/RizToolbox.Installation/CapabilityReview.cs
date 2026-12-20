using RizToolbox.Loader;
using RizToolbox.Sdk;
using static RizToolbox.Installation.Files;

namespace RizToolbox.Installation;

public sealed partial class PlayerInstaller
{
    /// <summary>Only validates known static requirements. A valid player profile
    /// does not guarantee an operation, a scene, or eligibility for scores.</summary>
    public static string[] CheckModCapabilities(PluginManifest manifest, string? game)
    {
        var notes = new List<string>();
        RuntimeConfiguration? configuration = null;
        void Check(string id, bool required)
        {
            var entry = SdkCapabilityGuide.Find(id);
            if (entry is null || entry.Mode == CapabilityMode.Reserved)
            {
                var reason = entry is null ? "当前 SDK 未声明" : "当前 SDK 预留，尚无服务";
                Require(!required || !id.StartsWith("riz.", StringComparison.Ordinal),
                    $"缺少必需能力 {id}。{reason}。请使用相匹配的模组与 Player 版本。");
                notes.Add((required ? "需要额外提供者 " : "可选能力不可用 ") + id);
                return;
            }
            if (entry.Mode == CapabilityMode.Developer)
            {
                if (game != null)
                {
                    configuration ??= RuntimeConfiguration.Load(Under(Root(game), RuntimePath));
                    if (configuration is not { IsValid:true, Mode:RuntimeMode.Developer, EnableProofPlugins:false })
                    {
                        Require(!required, $"必需能力 {id} 仅限开发模式。请先通过 Creator 启用开发面板并关闭验证插件。");
                        notes.Add($"可选能力 {id} 仅限开发模式。");
                        return;
                    }
                }
                notes.Add($"开发模式能力 {id}");
            }
            if (entry.Mode == CapabilityMode.LocalPlay)
                notes.Add("本地曲库可浏览。开局需要带独立游玩保护的本地谱版。");
            else if (entry.Mode == CapabilityMode.Experimental)
                notes.Add($"实验功能 {id} 需要额外适配。");
            if (entry.Score == CapabilityScoreEffect.Conditional)
                notes.Add("部分操作可能影响游玩。实际成绩处理取决于操作和局次。");
            else if (entry.Score == CapabilityScoreEffect.Isolated)
                notes.Add("涉及本地或替换谱面的游玩必须独立结算。");
        }
        foreach (var id in manifest.RequiredCapabilities ?? []) Check(id, true);
        foreach (var id in manifest.OptionalCapabilities ?? []) Check(id, false);
        return notes.Distinct(StringComparer.Ordinal).ToArray();
    }
}

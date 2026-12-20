using System.Text.Json;
using RizToolbox.Community;
using RizToolbox.Installation;

namespace RizToolbox.Player;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            using var payload = typeof(Program).Assembly.GetManifestResourceStream("player.zip")
                ?? throw new InvalidDataException("缺少安装载荷，请重新下载完整的 Player。");
            using var bundle = new PlayerBundle(payload);
            if (args is ["--verify"])
            {
                bundle.Verify();
                return 0;
            }
            ApplicationConfiguration.Initialize();
            if (args is ["--self-test", var folder, ..] && args.Length <= 4)
            {
                // No registry discovery, game files, Steam, installation or live window.
                if (Path.Exists(folder)) return 3;
                Directory.CreateDirectory(folder);
                bundle.Verify();
                var item = args.Length >= 3 ? PlayerInstaller.InspectArchive(args[2]) : null;
                using var window = new MainWindow(bundle, preview: true);
                var checks = window.CheckLayout(folder);
                PackageWindow.CheckLayout(folder);
                var previous = args.Length == 4 ? CommunityCatalog.Inspect(args[3]) : null;
                if (previous != null)
                {
                    using var dialog = new CommunityWindow(previous, true);
                    dialog.CheckLayout(folder);
                }
                File.WriteAllText(Path.Combine(folder, "verification.json"), JsonSerializer.Serialize(new
                {
                    bundle.Fingerprint, bundle.Manifest.TargetSteamBuildId, bundle.Manifest.Variant, Count = bundle.Manifest.Files.Length,
                    PreviewMod = item?.Id, Layout = checks, Community = previous
                }, new JsonSerializerOptions { WriteIndented = true }));
                return 0;
            }
            if (args.Length > 0) return 2;
            Application.Run(new MainWindow(bundle));
            return 0;
        }
        catch (Exception error)
        {
            if (args.Length == 0)
                MessageBox.Show(error.Message, "无法打开 RizToolbox", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else if (args is ["--self-test", var folder, ..] && Directory.Exists(folder))
            {
                try
                {
                    using var output = new StreamWriter(new FileStream(Path.Combine(folder,"error.txt"), FileMode.CreateNew));
                    output.WriteLine(error);
                }
                catch { }
            }
            return 1;
        }
    }
}

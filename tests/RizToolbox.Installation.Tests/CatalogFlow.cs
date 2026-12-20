using RizToolbox.Installation;
using RizToolbox.Sdk;
using static RizToolbox.Installation.Files;

internal static class CatalogFlow
{
    internal static void CheckPlayer(PlayerInstaller installer, string root, OfflineItem song, string copy,
        Action<bool,string> check)
    {
        IPackageInstaller player = installer;
        string incoming = Under(root,Data+"Inbox/chart.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(incoming)!);
        File.Copy(song.Archive,incoming);
        var archive = player.Catalog(root).Archives.Single();
        PackageRequest Propose()
        {
            var req = new PackageRequest(Guid.NewGuid(),"riz.mod-manager",PackageChange.Import,archive,song.Sha256,null);
            var json = Under(root,Data+"package-requests/"+req.Id.ToString("N")+".json");
            Save(json,req);
            return req;
        }
        var request = Propose();
        var initial = player.Review(root,request);
        player.Dismiss(root,request);
        check(player.Catalog(root).Pending.Count==0 && File.Exists(incoming) &&
            initial.Archive?.Sha256 == song.Sha256 && initial.Archive.IsMod==false,
            "Player reviews and dismisses a queued song without changing its archive");
        var reopened = player.Review(root,Propose());
        string installed = player.ApplyConfirmed(root,reopened);
        check(installed==copy[..^2]+"-3" && File.Exists(Path.Combine(installed,"song.json")) &&
            File.Exists(Path.Combine(copy,"song.json")) && player.Catalog(root).Pending.Count==0,
            "Player confirms queued song and keeps all three imports");
        check(player.Catalog(root).ManagedMods.Count==1,
            "only the externally imported mod has a package receipt");
    }
}

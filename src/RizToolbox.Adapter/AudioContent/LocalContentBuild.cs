using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.AudioContent;

// These LOCAL and Workshop entry layouts were checked against one image. A
// supported base adapter by itself is not evidence for the local run boundary.
internal static class LocalContentBuild
{
    internal const string Fingerprint = NativeFirstInstallImageProfile.Steam27110683;

    internal const string PlayArgument = "--riztoolbox-local-play";
    internal const string WorkshopArgument = "--riztoolbox-workshop-replacement";
    // A LOCAL Player carries a fixed request. It cannot grant native admission.
    // An ordinary Player never inspects local files to decide whether to load protection.
    internal static readonly bool PlayRequested = Requested(Environment.GetCommandLineArgs(), PlayArgument) ||
        LocalPlayerOptIn.FromPlayer(Path.GetDirectoryName(Environment.ProcessPath),
            NativeEngineTransportFirstInstall.ProductionStartupAdmissionKnown);
    internal static readonly bool WorkshopRequested = Requested(Environment.GetCommandLineArgs(), WorkshopArgument);

    internal static bool Requested(string[] arguments, string option) =>
        arguments.Skip(1).Contains(option, StringComparer.Ordinal);

    // Developer probes may inspect independently verified result boundaries
    // without a transport. Never publish a launcher on such a host.
    internal static bool CanProbeProtection(string fingerprint) => PlayRequested && fingerprint == Fingerprint;
    internal static bool HasPlayBackend(string fingerprint) =>
        CanProbeProtection(fingerprint) && NativeEngineTransportFirstInstall.ProductionStartupAdmissionKnown;

    internal static bool MatchesImage() =>
        FileHash.ComputeSha256(Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!, "GameAssembly.dll")) == Fingerprint;
}

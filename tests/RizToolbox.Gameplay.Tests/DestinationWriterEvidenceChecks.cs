using System.Runtime.InteropServices;
using Evidence = RizToolbox.Runtime.Hooks.NativePlaybackStockSourceHub.DestinationWriterEvidence;
using Row = RizToolbox.Runtime.Hooks.NativePlaybackStockSourceHub.DestinationWriterRow;

internal static class DestinationWriterEvidenceChecks
{
    internal static (string Name, Action Run)[] All => new (string Name, Action Run)[] {
        ("destination writer capture uses the fixed native wire layout", () =>
        {
            var header = Evidence.Create();
            if (header.Version != 1 || header.Size != Marshal.SizeOf<Evidence>() || header.Size != 736
                || Marshal.SizeOf<Row>() != 80 || Marshal.OffsetOf<Evidence>(nameof(Evidence.First)).ToInt32() != 96
                || Marshal.OffsetOf<Evidence>(nameof(Evidence.Eighth)).ToInt32() != 656
                || Marshal.OffsetOf<Row>(nameof(Row.Outcome)).ToInt32() != 72)
                throw new Exception("Destination writer capture ABI drifted.");
        }),
        ("destination writer refusal respects the count and reports incomplete evidence", () =>
        {
            var evidence = Evidence.Create();
            evidence.Flags = 7; evidence.Count = 8;
            evidence.BaselineWriter = 25; evidence.CurrentWriter = 34;
            evidence.Eighth.Sequence = 349; evidence.Eighth.ParentSequence = 347;
            var report = evidence.Describe();
            if (!report.Contains("writer=25->34") || !report.Contains("overflow=True, incomplete=True")
                || !report.Contains("[seq=349,") || !report.Contains("#347,"))
                throw new Exception("The last writer row or the evidence boundary was lost.");
            evidence.Count = 7;
            if (evidence.Describe().Contains("[seq=349,")) throw new Exception("An unused writer row was exposed.");
            evidence.Count = 9;
            if (evidence.Describe().Contains("[seq=")) throw new Exception("An oversized writer record was used.");
        })
    };
}

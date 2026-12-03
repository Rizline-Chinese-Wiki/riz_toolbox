using System.Runtime.InteropServices;
using Calls = RizToolbox.Runtime.Hooks.NativePlaybackStockSourceHub.DestinationCallEvidence;
using CallRow = RizToolbox.Runtime.Hooks.NativePlaybackStockSourceHub.DestinationCallRow;
using Evidence = RizToolbox.Runtime.Hooks.NativePlaybackStockSourceHub.DestinationWriterEvidence;
using Resume = RizToolbox.Runtime.Hooks.NativePlaybackStockSourceHub.DestinationResumeEvidence;
using ResumeLeaf = RizToolbox.Runtime.Hooks.NativePlaybackStockSourceHub.DestinationResumeLeaf;
using ResumeLeaves = RizToolbox.Runtime.Hooks.NativePlaybackStockSourceHub.DestinationResumeLeaves;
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
        }),
        ("destination caller projection binds the same initializer and respects the fixed row count", () =>
        {
            var calls = Calls.Create();
            if (calls.Size != Marshal.SizeOf<Calls>() || calls.Size != 344 || Marshal.SizeOf<CallRow>() != 40
                || Marshal.OffsetOf<Calls>(nameof(Calls.First)).ToInt32() != 24
                || Marshal.OffsetOf<CallRow>(nameof(CallRow.ParentCaller)).ToInt32() != 16)
                throw new Exception("Destination caller wire layout drifted.");
            calls.Flags = 1; calls.Count = 1; calls.InitializerOrdinal = 2;
            calls.First.Sequence = 18; calls.Second.Sequence = 19;
            var text = calls.Describe(2);
            if (!text.Contains("[seq=18,") || !text.Contains("caller=none") || text.Contains("[seq=19,")
                || calls.Describe(1) != string.Empty)
                throw new Exception("The caller projection read a foreign initializer or an out-of-count row.");
        }),
        ("destination Resume projection preserves the original call window for the same initializer", () =>
        {
            var evidence = Resume.Create();
            if (evidence.Size != Marshal.SizeOf<Resume>() || evidence.Size != 96
                || Marshal.OffsetOf<Resume>(nameof(Resume.EntryWriter)).ToInt32() != 48)
                throw new Exception("Destination Resume wire layout drifted.");
            evidence.InitializerOrdinal = 2;
            evidence.EntrySequence = 36; evidence.ExitSequence = 43;
            evidence.EntryWriter = 6; evidence.ExitWriter = 8;
            var text = evidence.Describe(2);
            if (!text.Contains("seq=(36,43]") || !text.Contains("writer=6->8") || evidence.Describe(1) != string.Empty)
                throw new Exception("The Resume original window lost its initializer identity or bounds.");
        }),
        ("destination Resume leaf projection retains raw arguments and physical exit for its own initializer", () =>
        {
            var leaves = ResumeLeaves.Create();
            if (leaves.Size != Marshal.SizeOf<ResumeLeaves>() || leaves.Size != 344 || Marshal.SizeOf<ResumeLeaf>() != 40
                || Marshal.OffsetOf<ResumeLeaves>(nameof(ResumeLeaves.First)).ToInt32() != 24)
                throw new Exception("Destination Resume leaf wire layout drifted.");
            leaves.InitializerOrdinal = 3;
            leaves.Count = 1;
            leaves.Flags = 4;
            leaves.First.ArgBits = 0x4058200000000000;
            leaves.First.PhysicalExit = 1;
            leaves.Second.ArgBits = 0x3f800000;
            var text = leaves.Describe(3);
            if (!text.Contains("argBits=0x4058200000000000") || !text.Contains("physicalExit=True")
                || !text.Contains("incomplete=True") || text.Contains("0x3f800000") || leaves.Describe(2) != string.Empty)
                throw new Exception("Resume leaf formatting lost its actual argument, physical exit or ordinal.");
        })
    };
}

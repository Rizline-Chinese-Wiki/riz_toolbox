using System.Runtime.InteropServices;
using System.Text;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class NativePlaybackStockSourceHub
{
    // Wire layout of RtPlaybackDestinationWriterEvidenceV1. Rows describe the
    // physical writes counted by the owner between AL0 and this capture.
    [StructLayout(LayoutKind.Sequential)]
    internal struct DestinationWriterEvidence
    {
        public uint Version, Size, Flags, Count;
        public ulong OwnerEpoch, InitializerOrdinal, FinalSequence;
        public ulong BaselineWriter, CurrentWriter, BaselineSource, CurrentSource, BaselineScheduling, CurrentScheduling;
        public uint OwnerThread, Reserved;
        public DestinationWriterRow First, Second, Third, Fourth, Fifth, Sixth, Seventh, Eighth;

        internal static DestinationWriterEvidence Create() => new() { Version = 1, Size = 736 };

        internal string Describe()
        {
            if (Version != 1 || Size != 736 || Count > 8 || (Flags & 1) == 0)
                return " No tracked writer history.";
            var text = new StringBuilder();
            text.Append($" Writer history: initializer={InitializerOrdinal}, ownerEpoch={OwnerEpoch}, finalSeq={FinalSequence}, ");
            text.Append($"ownerThread={OwnerThread}, writer={BaselineWriter}->{CurrentWriter}, source={BaselineSource}->{CurrentSource}, ");
            text.Append($"scheduling={BaselineScheduling}->{CurrentScheduling}, rows={Count}, overflow={(Flags & 2) != 0}, incomplete={(Flags & 4) != 0}.");
            foreach (ref readonly var row in MemoryMarshal.CreateReadOnlySpan(ref First, (int)Count))
            {
                text.Append($" [seq={row.Sequence}, role={row.Role}, slot={row.Slot}, receiver={row.Receiver}, outcome={row.Outcome}, thread={row.Thread}");
                if (row.ParentSequence != 0)
                    text.Append($", parent={row.ParentRole}#{row.ParentSequence}, parentSlot={row.ParentSlot}, parentWriter={row.ParentWriter}");
                text.Append($", writer={row.Writer}, source={row.Source}, scheduling={row.Scheduling}, flags=0x{row.Flags:x}]");
            }
            return text.ToString();
        }
    }

    internal enum DestinationWriterReceiver : uint { Unattributed, DestinationWrapper, DestinationBacking, OtherRetainedBacking }
    internal enum DestinationWriterOutcome : uint { InFlight, Returned, Abnormal, Unknown }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DestinationWriterRow
    {
        public ulong Sequence, ParentSequence, Writer, Source, Scheduling, ParentWriter;
        public NativePlaybackSourceRole Role;
        public uint Slot;
        public DestinationWriterReceiver Receiver;
        public NativePlaybackSourceRole ParentRole;
        public uint Thread, ParentSlot;
        public DestinationWriterOutcome Outcome;
        public uint Flags;
    }
}

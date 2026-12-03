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

    // The companion snapshot records the real return addresses of fence
    // advances. It adds no call classification or capture authority.
    [StructLayout(LayoutKind.Sequential)]
    internal struct DestinationCallEvidence
    {
        public uint Version, Size, Flags, Count;
        public ulong InitializerOrdinal;
        public DestinationCallRow First, Second, Third, Fourth, Fifth, Sixth, Seventh, Eighth;

        internal static DestinationCallEvidence Create() => new() { Version = 1, Size = 344 };

        internal string Describe(ulong ordinal)
        {
            if (Version != 1 || Size != 344 || Count > 8 || (Flags & 1) == 0
                || ordinal == 0 || InitializerOrdinal != ordinal) return string.Empty;
            var text = new StringBuilder($" Destination calls: rows={Count}, overflow={(Flags & 2) != 0}, incomplete={(Flags & 4) != 0}.");
            foreach (ref readonly var row in MemoryMarshal.CreateReadOnlySpan(ref First, (int)Count))
            {
                text.Append($" [seq={row.Sequence}, role={row.Role}, slot={row.Slot}, caller={DescribeCaller(row.Caller)}, outcome={row.Outcome}");
                if (row.ParentRole != 0) text.Append($", parent={row.ParentRole}@{DescribeCaller(row.ParentCaller)}");
                text.Append(']');
            }
            return text.ToString();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DestinationCallRow
    {
        public ulong Sequence, Caller, ParentCaller;
        public NativePlaybackSourceRole Role;
        public uint Slot;
        public NativePlaybackSourceRole ParentRole;
        public DestinationWriterOutcome Outcome;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DestinationResumeEvidence
    {
        public uint Version, Size;
        public DestinationWriterOutcome Outcome;
        public uint Repeated;
        public ulong InitializerOrdinal, Caller, EntrySequence, ExitSequence;
        public ulong EntryWriter, ExitWriter, EntrySource, ExitSource, EntryScheduling, ExitScheduling;

        internal static DestinationResumeEvidence Create() => new() { Version = 1, Size = 96 };

        internal string Describe(ulong ordinal)
        {
            if (Version != 1 || Size != 96 || ordinal == 0 || InitializerOrdinal != ordinal) return string.Empty;
            return $" Destination Resume original caller={DescribeCaller(Caller)}, outcome={Outcome}, repeated={Repeated != 0}, "
                + $"seq=({EntrySequence},{ExitSequence}], writer={EntryWriter}->{ExitWriter}, "
                + $"source={EntrySource}->{ExitSource}, scheduling={EntryScheduling}->{ExitScheduling}.";
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DestinationResumeLeaves
    {
        public uint Version, Size, Flags, Count;
        public ulong InitializerOrdinal;
        public DestinationResumeLeaf First, Second, Third, Fourth, Fifth, Sixth, Seventh, Eighth;

        internal static DestinationResumeLeaves Create() => new() { Version = 1, Size = 344 };

        internal string Describe(ulong ordinal)
        {
            if (Version != 1 || Size != 344 || Count > 8 || ordinal == 0 || InitializerOrdinal != ordinal) return string.Empty;
            var text = new StringBuilder($" Destination Resume leaves: count={Count}, incomplete={(Flags & 4) != 0}.");
            foreach (ref readonly var row in MemoryMarshal.CreateReadOnlySpan(ref First, (int)Count))
                text.Append($" [role={row.Role}, slot={row.Slot}, seq={row.Sequence}, caller={DescribeCaller(row.Caller)}, "
                    + $"argBits=0x{row.ArgBits:x}, outcome={row.Outcome}, physicalExit={row.PhysicalExit != 0}]");
            return text.ToString();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DestinationResumeLeaf
    {
        public ulong Caller, ArgBits, Sequence;
        public NativePlaybackSourceRole Role;
        public uint Slot;
        public DestinationWriterOutcome Outcome;
        public uint PhysicalExit;
    }

    private static string DescribeCaller(ulong caller)
    {
        if (caller == 0) return "none";
        if (!GetModuleHandleExForCallDiagnostic(6, unchecked((IntPtr)(long)caller), out var module))
            return "unmapped";
        try
        {
            var rva = caller - unchecked((ulong)module.ToInt64());
            return $"{Path.GetFileName(NativePlaybackExecutableSeal.ModulePath(module))}+0x{rva:x}";
        }
        catch (UnsupportedSignatureException) { return "unmapped"; }
    }

    // FROM_ADDRESS | UNCHANGED_REFCOUNT. This is a diagnostic projection only.
    [DllImport("kernel32", EntryPoint = "GetModuleHandleExW")]
    private static extern bool GetModuleHandleExForCallDiagnostic(uint flags, IntPtr address, out IntPtr module);
}

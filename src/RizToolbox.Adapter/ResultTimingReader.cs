using RizToolbox.Runtime;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter;

/// <summary>Optional summary only. A different game layout must not invalidate the score.</summary>
internal static class ResultTimingReader
{
    internal static ResultTiming? Read(NativeRuntime api, IntPtr result, bool published = false)
    {
        try
        {
            var type = api.Class("Assembly-CSharp.dll", "", "InsideLevelResult");
            if (api.ObjectClass(result) != type) return null;
            api.RequireInstanceFieldLayout(type, "early", "System.Int32", 0x48);
            api.RequireInstanceFieldLayout(type, "late", "System.Int32", 0x4c);
            int Count(string field) => published ? api.ReadWithPublication<int>(result, field) : api.Read<int>(result, field);
            return FromCounts(Count("early"), Count("late"));
        }
        catch (Exception e) when (e is MissingMemberException or NotSupportedException or TypeLoadException
            or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            return null;
        }
    }

    internal static ResultTiming? FromCounts(int early, int late)
        => early < 0 || late < 0 ? null : new(early, late);
}

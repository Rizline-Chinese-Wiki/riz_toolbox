using System.Runtime.InteropServices;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

// Measure allocation on the invoking thread with the existing synthetic metadata
// and actual argument/root handling. The game and its own allocations are absent.
internal static class InvocationCostChecks
{
    internal static void Buffers()
    {
        using var native = new FakeNative();
        foreach (var length in new[] { 0, 1, 8, 9, 128 })
        {
            native.Parameters = Enumerable.Repeat(native.Int32, length).ToArray();
            var depth = 0;
            var calls = 0;
            var outerTable = IntPtr.Zero;
            var outerException = IntPtr.Zero;
            A[] MakeArgs(int offset) => Enumerable.Range(1, length).Select(i => A.Value(offset + i)).ToArray();
            native.InspectInvocationBuffers = (arguments, exception) =>
            {
                calls++;
                if (arguments == IntPtr.Zero || exception == IntPtr.Zero || Marshal.ReadIntPtr(exception) != IntPtr.Zero)
                    throw new InvalidOperationException("Null invocation table or uninitialized exception.");
                if (depth == 1 && (arguments == outerTable || exception == outerException))
                    throw new InvalidOperationException("Reentrant call reused the caller's scratch space.");
                void VerifyTable()
                {
                    if (length == 0 && Marshal.ReadIntPtr(arguments) != IntPtr.Zero)
                        throw new InvalidOperationException("Unexpected zero-argument slot.");
                    for (var i = 0; i < length; i++)
                    {
                        var pointer = Marshal.ReadIntPtr(arguments, i * IntPtr.Size);
                        if (Marshal.ReadInt32(pointer) != depth * 1000 + i + 1)
                            throw new InvalidOperationException("Incorrect argument order or lifetime.");
                    }
                }
                VerifyTable();
                if (depth != 0) return;
                outerTable = arguments;
                outerException = exception;
                depth++;
                native.Api.Invoke(native.Method, native.Instance, MakeArgs(1000));
                depth--;
                VerifyTable();
            };
            native.Api.Invoke(native.Method, native.Instance, MakeArgs(0));
            if (calls != 2 || native.ActiveRoots != 0)
                throw new InvalidOperationException("Nested invocation missing or leaking roots.");
        }
    }

    internal static int Run()
    {
        using var native = new FakeNative();
        const int warmup = 500, count = 4096;
        void Measure(string name, int exports, int budget, IntPtr receiver, IntPtr[] parameters, Action invoke)
        {
            native.IsStatic = receiver == IntPtr.Zero;
            native.Parameters = parameters;
            for (var i = 0; i < warmup; ++i) invoke();
            var roots = native.NewRoots;
            var invocations = native.Invocations;
            native.BeginLowerIl2CppAudit();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < count; ++i) invoke();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            native.EndLowerIl2CppAudit();
            var expected = (native.IsStatic ? 0 : 1) + parameters.Count(x => x == native.Object);
            if (native.Invocations != invocations + count || native.NewRoots - roots != expected * count ||
                native.ActiveRoots != 0 || native.FreedRoots != native.NewRoots)
                throw new InvalidOperationException("Missing invocation or unbalanced roots in " + name);
            Console.WriteLine($"{name}: {bytes / count} managed bytes, {native.LowerIl2CppCalls / count} exports, {expected} roots per call");
            if (native.LowerIl2CppCalls != exports * count || native.LowerWorkerIl2CppCalls != 0)
                throw new InvalidOperationException("Native call count or thread changed in " + name);
            if (bytes > (long)budget * count)
                throw new InvalidOperationException($"Allocation budget of {budget} B/call exceeded in {name}.");
        }
        Measure("static", 5, 96, IntPtr.Zero, Array.Empty<IntPtr>(), () => native.Api.Invoke(native.Method, IntPtr.Zero));
        Measure("instance", 10, 144, native.Instance, Array.Empty<IntPtr>(), () => native.Api.Invoke(native.Method, native.Instance));
        Measure("scalar", 11, 304, native.Instance, new[] { native.Int32 }, () => native.Api.Invoke(native.Method, native.Instance, A.Value(1)));
        Measure("reference", 10, 288, IntPtr.Zero, new[] { native.Object }, () => native.Api.Invoke(native.Method, IntPtr.Zero, A.Ref(native.OtherObject)));
        Measure("pair", 20, 624, native.Instance, new[] { native.Object, native.Object },
            () => native.Api.Invoke(native.Method, native.Instance, A.Ref(native.OtherObject), A.Ref(native.Instance)));
        return 0;
    }
}

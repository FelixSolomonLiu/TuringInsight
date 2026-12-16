using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static class ComWrapperMemoryAudit
{
    public static void Verify(string output)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.WriteAllText(Path.Combine(output, "com-wrapper-memory-report.json"),
                JsonSerializer.Serialize(new { passed = true, skipped = "Windows COM regression probe" }));
            return;
        }
        var wrappers = new ProbeComWrappers();
        var target = new object();
        for (var i = 0; i < 1024; i++) Marshal.Release(wrappers.GetOrCreateComInterfaceForObject(target, CreateComInterfaceFlags.None));
        var before = RetainedBytes();
        const int calls = 1_000_000;
        for (var i = 0; i < calls; i++) Marshal.Release(wrappers.GetOrCreateComInterfaceForObject(target, CreateComInterfaceFlags.None));
        var growth = RetainedBytes() - before;
        GC.KeepAlive(target);
        GC.KeepAlive(wrappers);
        var passed = growth < 4L * 1024 * 1024;
        File.WriteAllText(Path.Combine(output, "com-wrapper-memory-report.json"), JsonSerializer.Serialize(new
        {
            passed, runtime = Environment.Version.ToString(), balancedCalls = calls,
            managedGrowthBytes = growth, budgetBytes = 4L * 1024 * 1024,
        }));
        Console.WriteLine($"COM wrapper probe: .NET {Environment.Version}, {calls:N0} balanced calls, {growth / 1048576d:F2} MiB retained growth.");
        if (!passed) throw new InvalidOperationException("The runtime retained duplicate COM diagnostic wrappers.");
    }

    private static long RetainedBytes()
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        return GC.GetTotalMemory(false);
    }

    private sealed unsafe class ProbeComWrappers : ComWrappers
    {
        private static readonly ComInterfaceEntry* Entries;
        static ProbeComWrappers()
        {
            GetIUnknownImpl(out var queryInterface, out var addRef, out var release);
            var vtable = (nint*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(ProbeComWrappers), 3 * sizeof(nint));
            vtable[0] = queryInterface; vtable[1] = addRef; vtable[2] = release;
            Entries = (ComInterfaceEntry*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(ProbeComWrappers), sizeof(ComInterfaceEntry));
            Entries->IID = new Guid("2cd9cf7e-e263-4de5-b147-05a04f799f31");
            Entries->Vtable = (nint)vtable;
        }
        protected override ComInterfaceEntry* ComputeVtables(object obj, CreateComInterfaceFlags flags, out int count)
        {
            count = 1;
            return Entries;
        }
        protected override object CreateObject(nint externalComObject, CreateObjectFlags flags) => throw new NotSupportedException();
        protected override void ReleaseObjects(IEnumerable objects) { }
    }
}

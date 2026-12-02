using Amiga;
using CopperStart.Dos;

namespace CopperOS.Shell.Dos;

/// <summary>Dispatches a child whose DOS-owned Shell image starts at its normal entry.</summary>
internal static class PublicShellWorkerStartup
{
    // NP_ExitData is set before the Process is scheduled. These values are
    // used only on a Process created by this Shell without an exit callback.
    public const uint Background = 0xc0530001;
    public const uint NewShell = 0xc0530002;

    internal static unsafe APTR ReceiveCurrentMessage(out APTR task)
    {
        task = global::Amiga.Exec.FindTask(CString.FromPointer(0));
        if (task.IsNull) return APTR.Null;
        var process = (Process*)task.Raw;
        var port = APTR.FromPointer((uint)&process->MessagePort);
        _ = global::Amiga.Exec.WaitPort(port);
        return global::Amiga.Exec.GetMsg(port);
    }

    public static unsafe bool TryRun(APTR task, out uint result)
    {
        result = 20;
        var memory = new CopperSharpNativeDosPlatform();
        if (!DosProcessCodec.IsMapped(ref memory, task)) return false;
        var process = (Process*)task.Raw;
        if (process->ExitCode.IsNotNull) return false;
        var marker = unchecked((uint)process->ExitData);
        if (marker != Background && marker != NewShell) return false;
        // Match the Shell-owned task identity as well as the private marker so
        // ordinary packet-started Shells retain their own exit data.
        var name = process->Task.Node.Name.Address;
        var expected = marker == Background ? (CString)"CopperOS background Shell" : (CString)"CopperOS child Shell";
        var suffix = ShellCString.SkipPrefix(name, expected);
        if ((suffix == null || *suffix != 0) && !PublicShellTaskIdentity.IsReservedName(name)) return false;
        process->ExitData = 0;
        result = marker == Background ? PublicShellBackgroundCore.Worker() : PublicShellNewProcessCore.Worker();
        return true;
    }
}

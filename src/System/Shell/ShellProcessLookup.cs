using System.Runtime.CompilerServices;
using Amiga;

namespace CopperOS.Shell;

internal static class ShellProcessLookup
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static APTR CurrentTask() => global::Amiga.Exec.FindTask(CString.FromPointer(0));

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static unsafe APTR FindCliOwner<TMemory>(ref TMemory memory, APTR cli,
        bool requireMappedCli = false) where TMemory : struct, IAmigaGuestMemory
    {
        var task = CurrentTask();
        if (cli.IsNull || !DosProcessCodec.IsMapped(ref memory, task) ||
            (requireMappedCli && !DosCommandLineInterfaceCodec.IsMapped(ref memory, cli)))
            return APTR.Null;
        return ((Process*)task.Raw)->CommandLineInterface.Address == cli ? task : APTR.Null;
    }
}

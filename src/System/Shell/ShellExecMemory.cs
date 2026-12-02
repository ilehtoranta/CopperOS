using System.Runtime.CompilerServices;
using Amiga;
using Exec = Amiga.Exec;

namespace CopperOS.Shell;

internal static class ShellExecMemory
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static APTR Allocate(uint size) =>
        APTR.FromPointer(Exec.AllocMem(size, Exec.MemoryFlags.Public));

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static APTR AllocateCleared(uint size) =>
        APTR.FromPointer(Exec.AllocMem(size, Exec.MemoryFlags.Public | Exec.MemoryFlags.Clear));

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Free(APTR address, uint size) => Exec.FreeMem(address.Raw, size);
}

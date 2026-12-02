using System.Runtime.CompilerServices;
using Amiga;

namespace CopperOS.Shell;

internal static class ShellDosLibrary
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static APTR Open() => global::Amiga.Exec.OpenLibraryRaw("dos.library", 37);
}

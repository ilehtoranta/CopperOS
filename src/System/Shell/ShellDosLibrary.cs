using System.Runtime.CompilerServices;
using Amiga;

namespace CopperOS.Shell;

internal static class ShellDosLibrary
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static APTR Open() => global::Amiga.Exec.OpenLibraryRaw("dos.library", 37);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Close(APTR library) => global::Amiga.Exec.CloseLibrary(library);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Close(APTR library, DOS.Error error)
    {
        PublicShellFileServices.SetError(library, error);
        global::Amiga.Exec.CloseLibrary(library);
    }
}

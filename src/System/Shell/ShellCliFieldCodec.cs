#if COPPEROS_PACKAGED_CLI_CODEC
global using ShellCliFieldCodec = CopperOS.Shell.PackagedCliFieldCodec;
using Amiga;

namespace CopperOS.Shell;

// The pinned host SDK predates the single-field CLI readers.
internal static class PackagedCliFieldCodec
{
    public static int ReadDefaultStack<TMemory>(ref TMemory memory, APTR cli)
        where TMemory : struct, IAmigaGuestMemory => DosCommandLineInterfaceCodec.Read(ref memory, cli).DefaultStack;

    public static int ReadFailLevel<TMemory>(ref TMemory memory, APTR cli)
        where TMemory : struct, IAmigaGuestMemory => DosCommandLineInterfaceCodec.Read(ref memory, cli).FailLevel;

    public static BPTR ReadCommandFile<TMemory>(ref TMemory memory, APTR cli)
        where TMemory : struct, IAmigaGuestMemory => DosCommandLineInterfaceCodec.Read(ref memory, cli).CommandFile;

    public static int ReadResult2<TMemory>(ref TMemory memory, APTR cli)
        where TMemory : struct, IAmigaGuestMemory => DosCommandLineInterfaceCodec.Read(ref memory, cli).Result2;
}
#else
global using ShellCliFieldCodec = Amiga.DosCommandLineInterfaceCodec;
#endif

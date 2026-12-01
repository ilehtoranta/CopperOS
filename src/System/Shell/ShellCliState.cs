using Amiga;

namespace CopperOS.Shell;

/// <summary>Shell access to the public fields of an AmigaDOS CLI.</summary>
public static unsafe class ShellCliState
{
    public static bool TryReadDefaultStack<TMemory>(ref TMemory memory, APTR cli,
        out int bytes) where TMemory : struct, IAmigaGuestMemory
    {
        bytes = 0;
        if (!Valid(ref memory, cli)) return false;
#if COPPEROS_NATIVE_SHELL
        bytes = unchecked(((CommandLineInterface*)cli.Raw)->DefaultStack << 2);
#else
        bytes = unchecked(ShellCliFieldCodec.ReadDefaultStack(ref memory, cli) << 2);
#endif
        return true;
    }

    public static bool TryWriteDefaultStack<TMemory>(ref TMemory memory, APTR cli,
        int bytes) where TMemory : struct, IAmigaGuestMemory
    {
        if (bytes < 0 || !Valid(ref memory, cli)) return false;
#if COPPEROS_NATIVE_SHELL
        ((CommandLineInterface*)cli.Raw)->DefaultStack = bytes >> 2;
#else
        DosCommandLineInterfaceCodec.WriteDefaultStack(ref memory, cli, bytes >> 2);
#endif
        return true;
    }

    public static bool TryReadFailureLimit<TMemory>(ref TMemory memory, APTR cli,
        out uint limit) where TMemory : struct, IAmigaGuestMemory
    {
        limit = 0;
        if (!Valid(ref memory, cli)) return false;
#if COPPEROS_NATIVE_SHELL
        var failLevel = ((CommandLineInterface*)cli.Raw)->FailLevel;
#else
        var failLevel = ShellCliFieldCodec.ReadFailLevel(ref memory, cli);
#endif
        limit = failLevel > 0 ? unchecked((uint)failLevel) :
            ShellScriptFrameCodec.DefaultFailureLimit;
        return true;
    }

    public static bool TryWriteFailureLimit<TMemory>(ref TMemory memory, APTR cli,
        uint limit) where TMemory : struct, IAmigaGuestMemory
    {
        if (limit > int.MaxValue || !Valid(ref memory, cli)) return false;
#if COPPEROS_NATIVE_SHELL
        ((CommandLineInterface*)cli.Raw)->FailLevel = unchecked((int)limit);
#else
        DosCommandLineInterfaceCodec.WriteFailLevel(ref memory, cli, unchecked((int)limit));
#endif
        return true;
    }

    /// <summary>Clears the length byte of the CLI-owned command-file BSTR.</summary>
    public static bool TryClearCommandFile<TMemory>(ref TMemory memory, APTR cli)
        where TMemory : struct, IAmigaGuestMemory
    {
        if (!Valid(ref memory, cli)) return false;
#if COPPEROS_NATIVE_SHELL
        var name = ((CommandLineInterface*)cli.Raw)->CommandFile.Address;
#else
        var name = ShellCliFieldCodec.ReadCommandFile(ref memory, cli).Address;
#endif
        if (name.IsNull || !memory.IsMapped(name, 1)) return false;
#if COPPEROS_NATIVE_SHELL
        *(byte*)name.Raw = 0;
#else
        memory.WriteUInt8(name, 0, 0);
#endif
        return true;
    }

    private static bool Valid<TMemory>(ref TMemory memory, APTR cli)
        where TMemory : struct, IAmigaGuestMemory =>
        cli.IsNotNull && cli.Raw <= uint.MaxValue - DosCommandLineInterfaceCodec.Size &&
        DosCommandLineInterfaceCodec.IsMapped(ref memory, cli);
}

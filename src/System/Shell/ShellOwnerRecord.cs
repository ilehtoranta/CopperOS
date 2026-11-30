using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Amiga;

namespace CopperOS.Shell;

/// <summary>Prefix shared by Shell-owned records stored in pr_ShellPrivate.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 16)]
internal struct ShellOwnerHeader
{
    public uint Magic;
    public uint Version;
    public APTR Process;
    public APTR Cli;
}

internal static class ShellOwnerRecord
{
    internal static bool IsMapped<TPlatform>(ref TPlatform platform, APTR record, uint size)
        where TPlatform : struct, IShellRunnerBindingPlatform =>
        record.Raw <= uint.MaxValue - size && platform.IsRunnerBindingMemory(record, size);

    // A caller must have established the mapped extent before using the header.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static unsafe uint ReadTag<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
#if COPPEROS_NATIVE_SHELL
        return ((ShellOwnerHeader*)record.Raw)->Magic;
#else
        return platform.ReadUInt32(record);
#endif
    }

    internal static unsafe bool Matches<TPlatform>(ref TPlatform platform, APTR record,
        uint version, APTR process, APTR cli) where TPlatform : struct, IShellRunnerBindingPlatform
    {
#if COPPEROS_NATIVE_SHELL
        var header = (ShellOwnerHeader*)record.Raw;
        return header->Version == version && header->Process == process && header->Cli == cli;
#else
        return platform.ReadUInt32(record, 4) == version && platform.ReadUInt32(record, 8) == process.Raw &&
            platform.ReadUInt32(record, 12) == cli.Raw;
#endif
    }

    internal static unsafe void Initialize<TPlatform>(ref TPlatform platform, APTR record,
        uint magic, uint version, APTR process, APTR cli) where TPlatform : struct, IShellRunnerBindingPlatform
    {
#if COPPEROS_NATIVE_SHELL
        var header = (ShellOwnerHeader*)record.Raw;
        header->Magic = magic;
        header->Version = version;
        header->Process = process;
        header->Cli = cli;
#else
        platform.WriteUInt32(record, 0, magic);
        platform.WriteUInt32(record, 4, version);
        platform.WriteUInt32(record, 8, process.Raw);
        platform.WriteUInt32(record, 12, cli.Raw);
#endif
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static unsafe void Invalidate<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
#if COPPEROS_NATIVE_SHELL
        ((ShellOwnerHeader*)record.Raw)->Magic = 0;
#else
        platform.WriteUInt32(record, 0, 0);
#endif
    }
}

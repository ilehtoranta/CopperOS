using Amiga;
using System.Runtime.InteropServices;

namespace CopperOS.Shell;

public enum ShellProcessStateFailure
{
    None, Invalid, AlreadyInstalled, NoMemory,
}

/// <summary>References to Shell-owned stream leases held by one process.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 12)]
public struct ShellStreamLeases
{
    public APTR Input;
    public APTR Output;
    public APTR Error;
}

/// <summary>Shell-owned process state retained across successive script runners.</summary>
public static class ShellProcessState
{
    private const uint HeaderSize = 32;
    private const uint CommandFileOffset = HeaderSize;
    private const uint CommandFileBytes = 256;
    private const uint StreamLeasesOffset = HeaderSize + CommandFileBytes;
    private const uint ContinuationHeadOffset = StreamLeasesOffset + 12;
    public const uint Size = ContinuationHeadOffset + 4;
    private const uint Magic = 0x53505354; // SPST
    private const uint Version = 2;
    private const uint MaximumBindings = 128;
    private const uint MaximumCommand = 31;

#if COPPEROS_NATIVE_SHELL
    [StructLayout(LayoutKind.Explicit, Size = (int)Size, Pack = 2)]
    private struct ProcessRecord
    {
        [FieldOffset(0)] public ShellOwnerHeader Header;
        [FieldOffset(16)] public APTR Previous;
        [FieldOffset(20)] public uint DisabledCommands;
        [FieldOffset(24)] public BPTR OriginalCommandFile;
        [FieldOffset(28)] public uint EndRequested;
        [FieldOffset((int)CommandFileOffset)] public byte CommandFileLength;
        [FieldOffset((int)StreamLeasesOffset)] public ShellStreamLeases Leases;
        [FieldOffset((int)ContinuationHeadOffset)] public APTR ContinuationHead;
    }

    private static unsafe ProcessRecord* GetRecord(APTR state) => (ProcessRecord*)state.Raw;
#endif

    /// <summary>Installs state below future runner bindings and preserves the prior process value.</summary>
    public static bool TryInstall<TPlatform>(ref TPlatform platform, APTR cli, out APTR state)
        where TPlatform : struct, IShellRunnerBindingPlatform =>
        TryInstall(ref platform, cli, out state, out _);

    public static unsafe bool TryInstall<TPlatform>(ref TPlatform platform, APTR cli,
        out APTR state, out ShellProcessStateFailure failure)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
        state = APTR.Null;
        failure = ShellProcessStateFailure.Invalid;
        if (!DosCommandLineInterfaceCodec.IsMapped(ref platform, cli) ||
            !ShellRunnerBinding.TryReadOwner(ref platform, cli, out var process, out var previous))
            return false;
        var tag = ReadRecordTag(ref platform, previous);
        if (tag == ShellRunnerBinding.Magic) return false;
        if (tag == Magic)
        {
            if (MatchesOwner(ref platform, previous, cli, process, HeaderSize, Version))
                failure = ShellProcessStateFailure.AlreadyInstalled;
            return false;
        }
#if COPPEROS_NATIVE_SHELL
        var commandLine = (CommandLineInterface*)cli.Raw;
        var commandFile = commandLine->CommandFile;
#else
        var commandFile = ShellCliFieldCodec.ReadCommandFile(ref platform, cli);
#endif
        var oldName = commandFile.Address;
        var oldLength = 0u;
        if (oldName.IsNotNull)
        {
            if (!platform.IsMapped(oldName, 1)) return false;
#if COPPEROS_NATIVE_SHELL
            oldLength = *(byte*)oldName.Raw;
#else
            oldLength = platform.ReadUInt8(oldName);
#endif
            if (oldName.Raw > uint.MaxValue - oldLength - 1 ||
                !platform.IsMapped(oldName, oldLength + 1)) return false;
        }
        var allocated = platform.AllocateRunnerMemory(Size);
        if (allocated.IsNull || (allocated.Raw & 3) != 0 ||
            !ShellOwnerRecord.IsMapped(ref platform, allocated, Size))
        {
            if (allocated.IsNotNull) platform.FreeRunnerMemory(allocated, Size);
            failure = ShellProcessStateFailure.NoMemory;
            return false;
        }
        platform.Clear(allocated, Size);
        ShellOwnerRecord.Initialize(ref platform, allocated, Magic, Version, process, cli);
#if COPPEROS_NATIVE_SHELL
        var record = GetRecord(allocated);
        record->Previous = previous;
        record->OriginalCommandFile = commandFile;
#else
        platform.WriteUInt32(allocated, 16, previous.Raw);
        platform.WriteUInt32(allocated, 24, commandFile.Raw);
#endif
        var ownedName = CommandFile(allocated);
        if (oldName.IsNotNull)
        {
#if COPPEROS_NATIVE_SHELL
            CopyCommandFile(ref platform, oldName, ownedName, oldLength + 1);
#else
            platform.Copy(oldName, ownedName, oldLength + 1);
#endif
        }
#if COPPEROS_NATIVE_SHELL
        commandLine->CommandFile = BPTR.FromAddress(ownedName);
        ((Process*)process.Raw)->ShellPrivate = allocated.Raw;
#else
        DosCommandLineInterfaceCodec.WriteCommandFile(ref platform, cli, BPTR.FromAddress(ownedName));
        DosProcessCodec.WriteShellPrivate(ref platform, process, allocated.Raw);
#endif
        state = allocated;
        failure = ShellProcessStateFailure.None;
        return true;
    }

    /// <summary>Finds state beneath validated nested runner bindings for the current CLI.</summary>
    public static bool TryFind<TPlatform>(ref TPlatform platform, APTR cli, out APTR state)
        where TPlatform : struct, IShellRunnerBindingPlatform =>
        TryFind(ref platform, cli, HeaderSize, out state);

    private static bool TryFind<TPlatform>(ref TPlatform platform, APTR cli, uint stateBytes, out APTR state)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
        state = APTR.Null;
        if (!DosCommandLineInterfaceCodec.IsMapped(ref platform, cli) ||
            !ShellRunnerBinding.TryReadOwner(ref platform, cli, out var process, out var current)) return false;
        for (var depth = 0u; depth < MaximumBindings && current.IsNotNull; depth++)
        {
            var tag = ReadRecordTag(ref platform, current);
            if (tag == Magic)
            {
                if (!MatchesOwner(ref platform, current, cli, process, stateBytes, Version)) return false;
                state = current;
                return true;
            }
            if (tag != ShellRunnerBinding.Magic) return true;
            if (!MatchesOwner(ref platform, current, cli, process, ShellRunnerBinding.Size, ShellRunnerBinding.Version) ||
                !ShellRunnerBinding.TryReadPrevious(ref platform, current, out var previous)) return false;
            current = previous;
        }
        return current.IsNull;
    }

    private static uint ReadRecordTag<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IShellRunnerBindingPlatform =>
        record.IsNotNull && (record.Raw & 3) == 0 && ShellOwnerRecord.IsMapped(ref platform, record, 4)
            ? ShellOwnerRecord.ReadTag(ref platform, record) : 0;

    private static bool MatchesOwner<TPlatform>(ref TPlatform platform, APTR record,
        APTR cli, APTR process, uint size, uint version)
        where TPlatform : struct, IShellRunnerBindingPlatform =>
        ShellOwnerRecord.IsMapped(ref platform, record, size) &&
        ShellOwnerRecord.Matches(ref platform, record, version, process, cli);

    private static unsafe APTR CommandFile(APTR state)
    {
#if COPPEROS_NATIVE_SHELL
        return APTR.FromPointer((uint)&GetRecord(state)->CommandFileLength);
#else
        return APTR.FromPointer(state.Raw + CommandFileOffset);
#endif
    }

    /// <summary>Copies a script path into the Shell-owned CLI command-file BSTR.</summary>
    public static unsafe bool TrySetCommandFile<TPlatform>(ref TPlatform platform, APTR cli,
        APTR text, uint length, out bool present) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        present = false;
        if (text.IsNull || length > 255 || text.Raw > uint.MaxValue - (length == 0 ? 1u : length) ||
            !platform.IsMapped(text, length == 0 ? 1u : length) ||
            !TryFind(ref platform, cli, out var state)) return false;
        if (state.IsNull) return true;
        present = true;
        if (!ShellOwnerRecord.IsMapped(ref platform, state, Size)) return false;
        var name = CommandFile(state);
#if COPPEROS_NATIVE_SHELL
        var commandLine = (CommandLineInterface*)cli.Raw;
        if (commandLine->CommandFile != BPTR.FromAddress(name)) return false;
#else
        if (ShellCliFieldCodec.ReadCommandFile(ref platform, cli) != BPTR.FromAddress(name)) return false;
#endif
        CopyCommandFile(ref platform, text, APTR.FromPointer(name.Raw + 1), length);
#if COPPEROS_NATIVE_SHELL
        GetRecord(state)->CommandFileLength = (byte)length;
#else
        platform.WriteUInt8(name, 0, (byte)length);
#endif
        return true;
    }

    private static unsafe void CopyCommandFile<TPlatform>(ref TPlatform platform, APTR text, APTR target, uint length)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
        if (length == 0 || text == target) return;
#if COPPEROS_NATIVE_SHELL
        if (text.Raw + length <= target.Raw || target.Raw + length <= text.Raw)
        {
            global::Amiga.Exec.CopyMem(text, target, length);
            return;
        }
#endif
        var backward = text.Raw < target.Raw && text.Raw + length > target.Raw;
        var offset = backward ? (int)length - 1 : 0;
        var step = backward ? -1 : 1;
        do
        {
#if COPPEROS_NATIVE_SHELL
            ((byte*)target.Raw)[offset] = ((byte*)text.Raw)[offset];
#else
            platform.WriteUInt8(target, offset, platform.ReadUInt8(text, offset));
#endif
            offset += step;
        } while (--length != 0);
    }

    /// <summary>Reads the enabled bit; absent state is reported separately.</summary>
    public static bool TryGetCommand<TPlatform>(ref TPlatform platform, APTR cli, uint command,
        out bool present, out uint enabled) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        present = false; enabled = 0;
        if (command == 0 || command > MaximumCommand || !TryFind(ref platform, cli, out var state)) return false;
        if (state.IsNull) return true;
        present = true;
        enabled = (ReadDisabledCommands(ref platform, state) & (1u << (int)(command - 1))) == 0 ? 1u : 0u;
        return true;
    }

    /// <summary>Changes a built-in command without allocating or modifying DOS-owned state.</summary>
    public static unsafe bool TrySetCommand<TPlatform>(ref TPlatform platform, APTR cli, uint command,
        uint enabled, out bool present) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        present = false;
        if (command == 0 || command > MaximumCommand || enabled > 1 ||
            !TryFind(ref platform, cli, out var state)) return false;
        if (state.IsNull) return true;
        present = true;
        var bit = 1u << (int)(command - 1);
        var mask = ReadDisabledCommands(ref platform, state);
#if COPPEROS_NATIVE_SHELL
        GetRecord(state)->DisabledCommands = enabled == 0 ? mask | bit : mask & ~bit;
#else
        platform.WriteUInt32(state, 20, enabled == 0 ? mask | bit : mask & ~bit);
#endif
        return true;
    }

    private static unsafe uint ReadDisabledCommands<TPlatform>(ref TPlatform platform, APTR state)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
#if COPPEROS_NATIVE_SHELL
        return GetRecord(state)->DisabledCommands;
#else
        return platform.ReadUInt32(state, 20);
#endif
    }

    /// <summary>Records an explicit request to end this Shell process.</summary>
    public static unsafe bool TryRequestEnd<TPlatform>(ref TPlatform platform, APTR cli)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
        if (!TryFind(ref platform, cli, out var state) || state.IsNull) return false;
#if COPPEROS_NATIVE_SHELL
        GetRecord(state)->EndRequested = 1;
#else
        platform.WriteUInt32(state, 28, 1);
#endif
        return true;
    }

    /// <summary>Distinguishes EndCLI from EOF on a noninteractive input.</summary>
    public static unsafe bool TryEndRequested<TPlatform>(ref TPlatform platform, APTR cli,
        out bool requested) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        requested = false;
        if (!TryFind(ref platform, cli, out var state) || state.IsNull) return false;
#if COPPEROS_NATIVE_SHELL
        requested = GetRecord(state)->EndRequested != 0;
#else
        requested = platform.ReadUInt32(state, 28) != 0;
#endif
        return true;
    }

    /// <summary>Reads the stream leases owned by the current Shell process.</summary>
    public static unsafe bool TryGetStreamLeases<TPlatform>(ref TPlatform platform, APTR cli,
        out ShellStreamLeases leases) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        leases = default;
        if (!TryFind(ref platform, cli, Size, out var state)) return false;
        if (state.IsNull) return true;
#if COPPEROS_NATIVE_SHELL
        leases = GetRecord(state)->Leases;
#else
        leases.Input = APTR.FromPointer(platform.ReadUInt32(state, (int)StreamLeasesOffset));
        leases.Output = APTR.FromPointer(platform.ReadUInt32(state, (int)StreamLeasesOffset + 4));
        leases.Error = APTR.FromPointer(platform.ReadUInt32(state, (int)StreamLeasesOffset + 8));
#endif
        return true;
    }

    /// <summary>Installs leases before a newly created Shell runs commands.</summary>
    public static unsafe bool TrySetStreamLeases<TPlatform>(ref TPlatform platform, APTR cli,
        APTR state, in ShellStreamLeases leases) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        if (state.IsNull || state.Raw > uint.MaxValue - Size ||
            !TryFind(ref platform, cli, Size, out var found) || found != state) return false;
#if COPPEROS_NATIVE_SHELL
        GetRecord(state)->Leases = leases;
#else
        platform.WriteUInt32(state, (int)StreamLeasesOffset, leases.Input.Raw);
        platform.WriteUInt32(state, (int)StreamLeasesOffset + 4, leases.Output.Raw);
        platform.WriteUInt32(state, (int)StreamLeasesOffset + 8, leases.Error.Raw);
#endif
        return true;
    }

    /// <summary>Reads the continuation chain owned by the current Shell process.</summary>
    public static bool TryGetContinuationHead<TPlatform>(ref TPlatform platform, APTR cli,
        out bool present, out APTR head) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        present = false;
        head = APTR.Null;
        if (!TryFind(ref platform, cli, Size, out var state)) return false;
        if (state.IsNull) return true;
        present = true;
        head = ReadContinuationHead(ref platform, state);
        return true;
    }

    /// <summary>Changes the current Shell's continuation chain head.</summary>
    public static unsafe bool TrySetContinuationHead<TPlatform>(ref TPlatform platform, APTR cli,
        APTR head) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        if (!TryFind(ref platform, cli, Size, out var state) || state.IsNull) return false;
#if COPPEROS_NATIVE_SHELL
        GetRecord(state)->ContinuationHead = head;
#else
        platform.WriteUInt32(state, (int)ContinuationHeadOffset, head.Raw);
#endif
        return true;
    }

    private static unsafe APTR ReadContinuationHead<TPlatform>(ref TPlatform platform, APTR state)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
#if COPPEROS_NATIVE_SHELL
        return GetRecord(state)->ContinuationHead;
#else
        return APTR.FromPointer(platform.ReadUInt32(state, (int)ContinuationHeadOffset));
#endif
    }

    /// <summary>Removes state only when all runner bindings have been released.</summary>
    public static unsafe bool TryRemove<TPlatform>(ref TPlatform platform, APTR cli, APTR state)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
        if (state.IsNull || (state.Raw & 3) != 0 ||
            !DosCommandLineInterfaceCodec.IsMapped(ref platform, cli) ||
            !ShellRunnerBinding.TryReadOwner(ref platform, cli, out var process, out var current) ||
            state != current || !ShellOwnerRecord.IsMapped(ref platform, state, Size) ||
            ShellOwnerRecord.ReadTag(ref platform, state) != Magic ||
            !ShellOwnerRecord.Matches(ref platform, state, Version, process, cli) ||
            ReadContinuationHead(ref platform, state).IsNotNull) return false;
        var name = CommandFile(state);
#if COPPEROS_NATIVE_SHELL
        var commandLine = (CommandLineInterface*)cli.Raw;
        if (commandLine->CommandFile != BPTR.FromAddress(name)) return false;
#else
        if (ShellCliFieldCodec.ReadCommandFile(ref platform, cli) != BPTR.FromAddress(name)) return false;
#endif
#if COPPEROS_NATIVE_SHELL
        var record = GetRecord(state);
        commandLine->CommandFile = record->OriginalCommandFile;
        ((Process*)process.Raw)->ShellPrivate = record->Previous.Raw;
#else
        var previous = platform.ReadUInt32(state, 16);
        var commandFile = BPTR.FromRaw(platform.ReadUInt32(state, 24));
        DosCommandLineInterfaceCodec.WriteCommandFile(ref platform, cli, commandFile);
        DosProcessCodec.WriteShellPrivate(ref platform, process, previous);
#endif
        ShellOwnerRecord.Invalidate(ref platform, state);
        platform.FreeRunnerMemory(state, Size);
        return true;
    }
}

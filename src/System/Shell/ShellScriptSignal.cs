using Amiga;
using System;
#if COPPEROS_NATIVE_SHELL
using System.Runtime.InteropServices;
#endif

namespace CopperOS.Shell;

/// <summary>Exec/DOS events which interrupt one Shell script step.</summary>
[Flags]
public enum ShellScriptSignalFlags : uint
{
    None = 0,
    Break = 1,
    CtrlC = 2,
    CtrlD = 4,
    Terminated = 8,
}

/// <summary>Fixed-width event returned by the platform signal boundary.</summary>
public struct ShellScriptSignalEvent
{
    public ShellScriptSignalEvent(
        ShellScriptSignalFlags flags,
        int result,
        uint sequence)
    {
        Flags = flags;
        Result = result;
        Sequence = sequence;
    }

    public ShellScriptSignalFlags Flags { get; set; }
    public int Result { get; set; }
    public uint Sequence { get; set; }
}

/// <summary>Guest-resident pending/acknowledged signal state.</summary>
public struct ShellScriptSignalState
{
    public ShellScriptSignalFlags Pending;
    public int Result;
    public uint Sequence;
    public uint AcknowledgedSequence;
}

/// <summary>Codec for the optional signal record attached to a script frame.</summary>
public static class ShellScriptSignalCodec
{
    public const uint Magic = 0x5343_5347;
    public const uint Version = 1;
    public const uint Size = 24;

#if COPPEROS_NATIVE_SHELL
    [StructLayout(LayoutKind.Sequential, Pack = 2, Size = (int)Size)]
    private struct SignalRecord
    {
        public uint Magic;
        public uint Version;
        public ShellScriptSignalState State;
    }

    private static unsafe SignalRecord* GetRecord<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IShellPlatform
    {
        if (record.IsNull || !platform.IsMapped(record, Size)) return null;
        var stored = (SignalRecord*)record.Raw;
        return stored->Magic == Magic && stored->Version == Version ? stored : null;
    }

    private static unsafe SignalRecord* GetPendingRecord<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IShellPlatform
    {
        var stored = GetRecord(ref platform, record);
        return stored != null && ValidFlags(stored->State.Pending) ? stored : null;
    }
#endif

    public static unsafe bool Initialize<TPlatform>(
        ref TPlatform platform,
        APTR record,
        in ShellScriptSignalState initial)
        where TPlatform : struct, IShellPlatform
    {
        if (!ValidFlags(initial.Pending) || record.IsNull ||
            !platform.IsMapped(record, Size))
            return false;
#if COPPEROS_NATIVE_SHELL
        var stored = (SignalRecord*)record.Raw;
        stored->State.Pending = initial.Pending;
        stored->State.Result = initial.Result;
        stored->State.Sequence = initial.Sequence;
        stored->State.AcknowledgedSequence = initial.AcknowledgedSequence;
        stored->Version = Version;
        stored->Magic = Magic;
#else
        platform.WriteUInt32(record, 0, Magic);
        platform.WriteUInt32(record, 4, Version);
        platform.WriteUInt32(record, 8, (uint)initial.Pending);
        platform.WriteUInt32(record, 12, unchecked((uint)initial.Result));
        platform.WriteUInt32(record, 16, initial.Sequence);
        platform.WriteUInt32(record, 20, initial.AcknowledgedSequence);
#endif
        return true;
    }

    public static unsafe bool TryRead<TPlatform>(
        ref TPlatform platform,
        APTR record,
        out ShellScriptSignalState state)
        where TPlatform : struct, IShellPlatform
    {
        state = default;
#if COPPEROS_NATIVE_SHELL
        var stored = GetRecord(ref platform, record);
        if (stored == null) return false;
        state.Pending = stored->State.Pending;
        state.Result = stored->State.Result;
        state.Sequence = stored->State.Sequence;
        state.AcknowledgedSequence = stored->State.AcknowledgedSequence;
#else
        if (record.IsNull || !platform.IsMapped(record, Size) ||
            platform.ReadUInt32(record, 0) != Magic ||
            platform.ReadUInt32(record, 4) != Version)
            return false;
        state.Pending = (ShellScriptSignalFlags)
            platform.ReadUInt32(record, 8);
        state.Result = unchecked((int)platform.ReadUInt32(record, 12));
        state.Sequence = platform.ReadUInt32(record, 16);
        state.AcknowledgedSequence = platform.ReadUInt32(record, 20);
#endif
        return ValidFlags(state.Pending);
    }

    public static unsafe bool TryRecord<TPlatform>(
        ref TPlatform platform,
        APTR record,
        in ShellScriptSignalEvent signal)
        where TPlatform : struct, IShellPlatform
    {
        if (!ValidFlags(signal.Flags)) return false;
#if COPPEROS_NATIVE_SHELL
        var stored = GetPendingRecord(ref platform, record);
        if (stored == null) return false;
        stored->State.Pending = signal.Flags;
        stored->State.Result = signal.Result;
        stored->State.Sequence = signal.Sequence;
#else
        if (!TryRead(ref platform, record, out _)) return false;
        platform.WriteUInt32(record, 8, (uint)signal.Flags);
        platform.WriteUInt32(record, 12, unchecked((uint)signal.Result));
        platform.WriteUInt32(record, 16, signal.Sequence);
#endif
        return true;
    }

    public static unsafe bool TryAcknowledge<TPlatform>(
        ref TPlatform platform,
        APTR record,
        uint sequence)
        where TPlatform : struct, IShellPlatform
    {
#if COPPEROS_NATIVE_SHELL
        var stored = GetPendingRecord(ref platform, record);
        if (stored == null || stored->State.Sequence != sequence) return false;
        stored->State.Pending = ShellScriptSignalFlags.None;
        stored->State.AcknowledgedSequence = sequence;
#else
        if (!TryRead(ref platform, record, out var state) ||
            state.Sequence != sequence)
            return false;
        platform.WriteUInt32(record, 8, 0);
        platform.WriteUInt32(record, 20, sequence);
#endif
        return true;
    }

    private static bool ValidFlags(ShellScriptSignalFlags flags) =>
        ((uint)flags & ~(uint)(ShellScriptSignalFlags.Break |
            ShellScriptSignalFlags.CtrlC |
            ShellScriptSignalFlags.CtrlD |
            ShellScriptSignalFlags.Terminated)) == 0;
}

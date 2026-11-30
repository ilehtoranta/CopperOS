using Amiga;
using System.Runtime.InteropServices;

namespace CopperOS.Shell;

/// <summary>Guest-resident metadata for one bounded script input buffer.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 36)]
public struct ShellScriptInputState
{
    public BPTR Handle;
    public APTR Buffer;
    public uint Capacity;
    public uint Length;
    public uint Cursor;
    public uint Line;
    public uint Offset;
    public uint EndOfFile;
    public uint Error;
}

/// <summary>
/// Encodes script input metadata without storing the script itself.  The
/// actual bytes remain in the caller/platform-owned bounded buffer.
/// </summary>
public static class ShellScriptInputCodec
{
    public const uint Magic = 0x5343_494E;
    public const uint Version = 1;
    public const uint Size = 44;

#if COPPEROS_NATIVE_SHELL
    [StructLayout(LayoutKind.Sequential, Pack = 2, Size = (int)Size)]
    private struct InputRecord
    {
        public uint Magic;
        public uint Version;
        public ShellScriptInputState State;
    }

    private static unsafe InputRecord* GetRecord(APTR record) => (InputRecord*)record.Raw;

    private static unsafe ShellScriptInputState* GetValidState<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IShellPlatform
    {
        if (!HasHeader(ref platform, record)) return null;
        var state = &GetRecord(record)->State;
        return ValidState(ref platform, in *state) ? state : null;
    }
#endif

    public static unsafe bool Initialize<TPlatform>(
        ref TPlatform platform,
        APTR record,
        in ShellScriptInputState initial)
        where TPlatform : struct, IShellPlatform
    {
        if (!ValidState(ref platform, in initial) || record.IsNull || !platform.IsMapped(record, Size))
            return false;
#if COPPEROS_NATIVE_SHELL
        var input = GetRecord(record);
        input->State = initial;
        input->Version = Version;
        input->Magic = Magic;
#else
        platform.WriteUInt32(record, 0, Magic);
        platform.WriteUInt32(record, 4, Version);
        platform.WriteUInt32(record, 8, initial.Handle.Raw);
        platform.WriteUInt32(record, 12, initial.Buffer.Raw);
        platform.WriteUInt32(record, 16, initial.Capacity);
        platform.WriteUInt32(record, 20, initial.Length);
        platform.WriteUInt32(record, 24, initial.Cursor);
        platform.WriteUInt32(record, 28, initial.Line);
        platform.WriteUInt32(record, 32, initial.Offset);
        platform.WriteUInt32(record, 36, initial.EndOfFile);
        platform.WriteUInt32(record, 40, initial.Error);
#endif
        return true;
    }

    public static unsafe bool TryRead<TPlatform>(
        ref TPlatform platform,
        APTR record,
        out ShellScriptInputState state)
        where TPlatform : struct, IShellPlatform
    {
        state = default;
        if (!HasHeader(ref platform, record)) return false;
#if COPPEROS_NATIVE_SHELL
        state = GetRecord(record)->State;
#else
        state.Handle = BPTR.FromRaw(platform.ReadUInt32(record, 8));
        state.Buffer = APTR.FromPointer(platform.ReadUInt32(record, 12));
        state.Capacity = platform.ReadUInt32(record, 16);
        state.Length = platform.ReadUInt32(record, 20);
        state.Cursor = platform.ReadUInt32(record, 24);
        state.Line = platform.ReadUInt32(record, 28);
        state.Offset = platform.ReadUInt32(record, 32);
        state.EndOfFile = platform.ReadUInt32(record, 36);
        state.Error = platform.ReadUInt32(record, 40);
#endif
        return ValidState(ref platform, in state);
    }

    public static unsafe bool TryRecordLine<TPlatform>(
        ref TPlatform platform,
        APTR record,
        uint line,
        uint offset,
        uint length,
        uint endOfFile)
        where TPlatform : struct, IShellPlatform
    {
        if (endOfFile > 1) return false;
#if COPPEROS_NATIVE_SHELL
        var state = GetValidState(ref platform, record);
        if (state == null || length >= state->Capacity) return false;
#else
        if (!TryRead(ref platform, record, out var state) || length >= state.Capacity) return false;
#endif
        RecordLine(ref platform, record, line, offset, length, endOfFile);
        return true;
    }

    internal static unsafe bool TryRecordSourceLine<TPlatform>(ref TPlatform platform,
        in ShellScriptFrameState frame, in ShellScriptStepWorkspace workspace, uint length, uint endOfFile)
        where TPlatform : struct, IShellPlatform
    {
        if (endOfFile > 1) return false;
#if COPPEROS_NATIVE_SHELL
        var state = GetValidState(ref platform, frame.InputState);
        if (state == null || state->Handle.Raw != frame.Input.Raw || state->Buffer != workspace.Line ||
            state->Capacity > workspace.LineCapacity || length >= state->Capacity) return false;
#else
        if (!TryRead(ref platform, frame.InputState, out var state) ||
            state.Handle.Raw != frame.Input.Raw || state.Buffer != workspace.Line ||
            state.Capacity > workspace.LineCapacity || length >= state.Capacity) return false;
#endif
        RecordLine(ref platform, frame.InputState, frame.CurrentLine, frame.CurrentOffset, length, endOfFile);
        return true;
    }

    private static unsafe void RecordLine<TPlatform>(ref TPlatform platform, APTR record,
        uint line, uint offset, uint length, uint endOfFile) where TPlatform : struct, IShellPlatform
    {
#if COPPEROS_NATIVE_SHELL
        var input = GetRecord(record);
        input->State.Length = length;
        input->State.Cursor = 0;
        input->State.Line = line;
        input->State.Offset = offset;
        input->State.EndOfFile = endOfFile;
        input->State.Error = 0;
#else
        platform.WriteUInt32(record, 20, length);
        platform.WriteUInt32(record, 24, 0);
        platform.WriteUInt32(record, 28, line);
        platform.WriteUInt32(record, 32, offset);
        platform.WriteUInt32(record, 36, endOfFile);
        platform.WriteUInt32(record, 40, 0);
#endif
    }

    public static unsafe bool TrySetCursor<TPlatform>(
        ref TPlatform platform,
        APTR record,
        uint cursor)
        where TPlatform : struct, IShellPlatform
    {
#if COPPEROS_NATIVE_SHELL
        var state = GetValidState(ref platform, record);
        if (state == null || cursor > state->Length) return false;
        state->Cursor = cursor;
#else
        if (!TryRead(ref platform, record, out var state) || cursor > state.Length) return false;
        platform.WriteUInt32(record, 24, cursor);
#endif
        return true;
    }

    public static unsafe bool TrySetError<TPlatform>(
        ref TPlatform platform,
        APTR record,
        uint error)
        where TPlatform : struct, IShellPlatform
    {
#if COPPEROS_NATIVE_SHELL
        var state = GetValidState(ref platform, record);
        if (state == null) return false;
        state->Error = error;
#else
        if (!TryRead(ref platform, record, out _)) return false;
        platform.WriteUInt32(record, 40, error);
#endif
        return true;
    }

    private static bool ValidBuffer<TPlatform>(
        ref TPlatform platform,
        APTR buffer,
        uint capacity)
        where TPlatform : struct, IShellPlatform =>
        !buffer.IsNull && capacity >= 2 &&
        buffer.Raw <= uint.MaxValue - capacity &&
        platform.IsMapped(buffer, capacity);

    private static bool ValidState<TPlatform>(ref TPlatform platform, in ShellScriptInputState state)
        where TPlatform : struct, IShellPlatform =>
        ValidBuffer(ref platform, state.Buffer, state.Capacity) &&
        state.Length < state.Capacity && state.Cursor <= state.Length && state.EndOfFile <= 1;

    private static unsafe bool HasHeader<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IShellPlatform
    {
        if (record.IsNull || !platform.IsMapped(record, Size)) return false;
#if COPPEROS_NATIVE_SHELL
        var input = GetRecord(record);
        return input->Magic == Magic && input->Version == Version;
#else
        return platform.ReadUInt32(record, 0) == Magic && platform.ReadUInt32(record, 4) == Version;
#endif
    }
}

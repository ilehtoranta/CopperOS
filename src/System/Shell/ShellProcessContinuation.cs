using Amiga;
using System;
#if COPPEROS_NATIVE_SHELL
using CopperStart.Dos;
#endif

namespace CopperOS.Shell;

/// <summary>Lifecycle states for one DOS-owned child-process continuation.</summary>
public enum ShellProcessContinuationState : uint
{
    Pending = 1,
    Running = 2,
    Completed = 3,
    Aborted = 4,
    Failed = 5,
}

/// <summary>Resources whose lifetime belongs to one child continuation.</summary>
[Flags]
public enum ShellProcessContinuationFlags : uint
{
    None = 0,
    InputOwned = 1,
    OutputOwned = 2,
    ErrorOwned = 4,
    DirectoryOwned = 8,
    RecordOwned = 16,
    ResourcesClosed = 0x8000_0000,
}

/// <summary>
/// Fixed-width guest record for asynchronous Shell/DOS process ownership.
/// The record contains no task, delegate, object, or host handle; DOS owns
/// allocation, scheduling, child identity, and eventual reclamation.
/// </summary>
public struct ShellProcessContinuation
{
    public APTR ParentCli;
    public APTR ChildCli;
    public BPTR Input;
    public BPTR Output;
    public BPTR Error;
    public BPTR CurrentDirectory;
    public APTR Command;
    public uint CommandLength;
    public ShellProcessContinuationState State;
    public int Result;
    public uint Flags;
}

internal struct ShellProcessContinuationStatus
{
    public APTR ParentCli;
    public ShellProcessContinuationState State;
    public int Result;
    public uint Flags;
}

/// <summary>Codec for one guest-resident process continuation.</summary>
public static class ShellProcessContinuationCodec
{
#if COPPEROS_NATIVE_SHELL
    public const uint Magic = DosChildContinuationCodec.Magic;
    public const uint Version = DosChildContinuationCodec.Version;
    public const uint Size = DosChildContinuationCodec.Size;

    private static unsafe DosChildContinuationRecord* GetRecord(APTR record) =>
        (DosChildContinuationRecord*)record.Raw;
#else
    public const uint Magic = 0x5343_5052;
    public const uint Version = 1;
    public const uint Size = 52;
#endif

    public static unsafe bool Initialize<TPlatform>(
        ref TPlatform platform,
        APTR record,
        in ShellProcessContinuation initial)
        where TPlatform : struct, IShellPlatform
    {
        if (!ValidState(initial.State) || !ValidFlags(
                (ShellProcessContinuationFlags)initial.Flags) ||
            record.IsNull ||
            !platform.IsMapped(record, Size))
            return false;
#if COPPEROS_NATIVE_SHELL
        var stored = GetRecord(record);
        stored->ParentCli = initial.ParentCli;
        stored->ChildCli = initial.ChildCli;
        stored->Input = initial.Input;
        stored->Output = initial.Output;
        stored->Error = initial.Error;
        stored->CurrentDirectory = initial.CurrentDirectory;
        stored->Command = initial.Command;
        stored->CommandLength = initial.CommandLength;
        stored->State = (DosChildContinuationState)initial.State;
        stored->Result = initial.Result;
        stored->Flags = initial.Flags;
        stored->Version = Version;
        stored->Magic = Magic;
#else
        platform.WriteUInt32(record, 0, Magic);
        platform.WriteUInt32(record, 4, Version);
        platform.WriteUInt32(record, 8, initial.ParentCli.Raw);
        platform.WriteUInt32(record, 12, initial.ChildCli.Raw);
        platform.WriteUInt32(record, 16, initial.Input.Raw);
        platform.WriteUInt32(record, 20, initial.Output.Raw);
        platform.WriteUInt32(record, 24, initial.Error.Raw);
        platform.WriteUInt32(record, 28, initial.CurrentDirectory.Raw);
        platform.WriteUInt32(record, 32, initial.Command.Raw);
        platform.WriteUInt32(record, 36, initial.CommandLength);
        platform.WriteUInt32(record, 40, (uint)initial.State);
        platform.WriteUInt32(record, 44, unchecked((uint)initial.Result));
        platform.WriteUInt32(record, 48, initial.Flags);
#endif
        return true;
    }

    public static unsafe bool TryRead<TPlatform>(
        ref TPlatform platform,
        APTR record,
        out ShellProcessContinuation state)
        where TPlatform : struct, IShellPlatform
    {
        state = default;
        if (!HasHeader(ref platform, record)) return false;
#if COPPEROS_NATIVE_SHELL
        var stored = GetRecord(record);
        state.ParentCli = stored->ParentCli;
        state.ChildCli = stored->ChildCli;
        state.Input = stored->Input;
        state.Output = stored->Output;
        state.Error = stored->Error;
        state.CurrentDirectory = stored->CurrentDirectory;
        state.Command = stored->Command;
        state.CommandLength = stored->CommandLength;
        state.State = (ShellProcessContinuationState)stored->State;
        state.Result = stored->Result;
        state.Flags = stored->Flags;
#else
        state.ParentCli = APTR.FromPointer(platform.ReadUInt32(record, 8));
        state.ChildCli = APTR.FromPointer(platform.ReadUInt32(record, 12));
        state.Input = BPTR.FromRaw(platform.ReadUInt32(record, 16));
        state.Output = BPTR.FromRaw(platform.ReadUInt32(record, 20));
        state.Error = BPTR.FromRaw(platform.ReadUInt32(record, 24));
        state.CurrentDirectory = BPTR.FromRaw(
            platform.ReadUInt32(record, 28));
        state.Command = APTR.FromPointer(platform.ReadUInt32(record, 32));
        state.CommandLength = platform.ReadUInt32(record, 36);
        state.State = (ShellProcessContinuationState)
            platform.ReadUInt32(record, 40);
        state.Result = unchecked((int)platform.ReadUInt32(record, 44));
        state.Flags = platform.ReadUInt32(record, 48);
#endif
        return ValidState(state.State) && ValidFlags(
            (ShellProcessContinuationFlags)state.Flags);
    }

    internal static unsafe bool TryReadStatus<TPlatform>(ref TPlatform platform, APTR record,
        out ShellProcessContinuationStatus status) where TPlatform : struct, IShellPlatform
    {
        status = default;
        if (!HasHeader(ref platform, record)) return false;
#if COPPEROS_NATIVE_SHELL
        var stored = GetRecord(record);
        status.ParentCli = stored->ParentCli;
        status.State = (ShellProcessContinuationState)stored->State;
        status.Result = stored->Result;
        status.Flags = stored->Flags;
#else
        status.ParentCli = APTR.FromPointer(platform.ReadUInt32(record, 8));
        status.State = (ShellProcessContinuationState)platform.ReadUInt32(record, 40);
        status.Result = unchecked((int)platform.ReadUInt32(record, 44));
        status.Flags = platform.ReadUInt32(record, 48);
#endif
        return ValidState(status.State) && ValidFlags((ShellProcessContinuationFlags)status.Flags);
    }

    public static bool TrySetState<TPlatform>(
        ref TPlatform platform,
        APTR record,
        ShellProcessContinuationState state)
        where TPlatform : struct, IShellPlatform
    {
        if (!ValidState(state) || !TryReadStatus(ref platform, record, out _))
            return false;
        WriteOutcome(ref platform, record, state, 0, writeResult: false);
        return true;
    }

    public static bool TryRecordResult<TPlatform>(
        ref TPlatform platform,
        APTR record,
        int result,
        ShellProcessContinuationState state)
        where TPlatform : struct, IShellPlatform
    {
        if (!ValidState(state) || !TryReadStatus(ref platform, record, out _))
            return false;
        WriteOutcome(ref platform, record, state, result, writeResult: true);
        return true;
    }

    public static bool TrySetFlags<TPlatform>(
        ref TPlatform platform,
        APTR record,
        ShellProcessContinuationFlags flags)
        where TPlatform : struct, IShellPlatform
    {
        if (!ValidFlags(flags) || !TryReadStatus(ref platform, record, out _))
            return false;
        WriteFlags(ref platform, record, (uint)flags);
        return true;
    }

    internal static bool TryMarkResourcesClosed<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IShellPlatform
    {
        if (!TryReadStatus(ref platform, record, out var current)) return false;
        WriteFlags(ref platform, record, current.Flags | (uint)ShellProcessContinuationFlags.ResourcesClosed);
        return true;
    }

    internal static bool TryTransition<TPlatform>(ref TPlatform platform, APTR record,
        ShellProcessContinuationState next, int result) where TPlatform : struct, IShellPlatform
    {
        if (!TryReadStatus(ref platform, record, out var current) || !CanTransition(current.State, next))
            return false;
        WriteOutcome(ref platform, record, next, result, next != ShellProcessContinuationState.Running);
        return true;
    }

    internal static bool TryReconcile<TPlatform>(ref TPlatform platform, APTR record, APTR cli,
        ShellProcessContinuationState observed, int observedResult, out int result)
        where TPlatform : struct, IShellPlatform
    {
        result = 0;
        if (!TryReadStatus(ref platform, record, out var current) ||
            (current.ParentCli.IsNotNull && current.ParentCli != cli)) return false;

        // DOS can publish the terminal result before the first poll. Accept an
        // identical observation without writing to the already-terminal record.
        if (current.State == observed)
        {
            if (IsTerminal(observed) && observedResult != current.Result) return false;
            result = current.Result;
            return true;
        }
        if (!IsTerminal(observed) || !CanTransition(current.State, observed)) return false;
        WriteOutcome(ref platform, record, observed, observedResult, writeResult: true);
        result = observedResult;
        return true;
    }

    private static bool CanTransition(ShellProcessContinuationState current, ShellProcessContinuationState next) =>
        next switch
        {
            ShellProcessContinuationState.Running => current == ShellProcessContinuationState.Pending,
            ShellProcessContinuationState.Completed => current == ShellProcessContinuationState.Running,
            ShellProcessContinuationState.Aborted or ShellProcessContinuationState.Failed => !IsTerminal(current),
            _ => false,
        };

    private static bool IsTerminal(ShellProcessContinuationState state) =>
        state is ShellProcessContinuationState.Completed or ShellProcessContinuationState.Aborted or ShellProcessContinuationState.Failed;

    internal static bool ValidState(ShellProcessContinuationState state) =>
        state is ShellProcessContinuationState.Pending or
            ShellProcessContinuationState.Running or
            ShellProcessContinuationState.Completed or
            ShellProcessContinuationState.Aborted or
            ShellProcessContinuationState.Failed;

    private static bool ValidFlags(ShellProcessContinuationFlags flags) =>
        ((uint)flags & ~((uint)ShellProcessContinuationFlags.InputOwned |
            (uint)ShellProcessContinuationFlags.OutputOwned |
            (uint)ShellProcessContinuationFlags.ErrorOwned |
            (uint)ShellProcessContinuationFlags.DirectoryOwned |
            (uint)ShellProcessContinuationFlags.RecordOwned |
            (uint)ShellProcessContinuationFlags.ResourcesClosed)) == 0;

    private static unsafe bool HasHeader<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IShellPlatform
    {
        if (record.IsNull || !platform.IsMapped(record, Size)) return false;
#if COPPEROS_NATIVE_SHELL
        var stored = GetRecord(record);
        return stored->Magic == Magic && stored->Version == Version;
#else
        return platform.ReadUInt32(record, 0) == Magic && platform.ReadUInt32(record, 4) == Version;
#endif
    }

    private static unsafe void WriteOutcome<TPlatform>(ref TPlatform platform, APTR record,
        ShellProcessContinuationState state, int result, bool writeResult) where TPlatform : struct, IShellPlatform
    {
#if COPPEROS_NATIVE_SHELL
        var stored = GetRecord(record);
        stored->State = (DosChildContinuationState)state;
        if (writeResult) stored->Result = result;
#else
        platform.WriteUInt32(record, 40, (uint)state);
        if (writeResult) platform.WriteUInt32(record, 44, unchecked((uint)result));
#endif
    }

    private static unsafe void WriteFlags<TPlatform>(ref TPlatform platform, APTR record,
        uint flags) where TPlatform : struct, IShellPlatform
    {
#if COPPEROS_NATIVE_SHELL
        GetRecord(record)->Flags = flags;
#else
        platform.WriteUInt32(record, 48, flags);
#endif
    }
}

/// <summary>
/// Validates the lifecycle edges used by the DOS scheduler owner. No method
/// allocates, waits, or invokes a callback; each transition is one bounded
/// guest-record update.
/// </summary>
public static class ShellProcessContinuationTransitions
{
    public static bool TryStart<TPlatform>(
        ref TPlatform platform,
        APTR record)
        where TPlatform : struct, IShellPlatform =>
        ShellProcessContinuationCodec.TryTransition(ref platform, record,
            ShellProcessContinuationState.Running, 0);

    public static bool TryComplete<TPlatform>(
        ref TPlatform platform,
        APTR record,
        int result)
        where TPlatform : struct, IShellPlatform =>
        ShellProcessContinuationCodec.TryTransition(ref platform, record,
            ShellProcessContinuationState.Completed, result);

    public static bool TryAbort<TPlatform>(
        ref TPlatform platform,
        APTR record,
        int result)
        where TPlatform : struct, IShellPlatform =>
        ShellProcessContinuationCodec.TryTransition(ref platform, record,
            ShellProcessContinuationState.Aborted, result);

    public static bool TryFail<TPlatform>(
        ref TPlatform platform,
        APTR record,
        int result)
        where TPlatform : struct, IShellPlatform =>
        ShellProcessContinuationCodec.TryTransition(ref platform, record,
            ShellProcessContinuationState.Failed, result);
}

/// <summary>Non-blocking reconciliation of one DOS completion observation.</summary>
public static class ShellProcessContinuationPolling
{
    public static bool TryPoll<TPlatform>(
        ref TPlatform platform,
        APTR cli,
        APTR continuation,
        out ShellProcessContinuationState state,
        out int result)
        where TPlatform : struct, IShellPlatform
    {
        state = default;
        result = 0;
        if (cli.IsNull || continuation.IsNull ||
            !platform.TryPollShellContinuation(
                cli, continuation, out var observed, out var observedResult) ||
            !ShellProcessContinuationCodec.ValidState(observed) ||
            !ShellProcessContinuationCodec.TryReconcile(ref platform, continuation, cli,
                observed, observedResult, out result))
            return false;
        state = observed;
        return true;
    }
}

/// <summary>
/// Acknowledges a terminal continuation after DOS-owned resource retirement.
/// Child handle snapshots are never reclaimed by Shell. A failed
/// acknowledgement leaves the flags intact so the owner can retry.
/// </summary>
public static class ShellProcessContinuationTeardown
{
    public static bool TryRelease<TPlatform>(
        ref TPlatform platform,
        APTR cli,
        APTR continuation)
        where TPlatform : struct, IShellPlatform
    {
        if (cli.IsNull || continuation.IsNull ||
            !ShellProcessContinuationCodec.TryReadStatus(
                ref platform, continuation, out var current) ||
            (current.ParentCli.IsNotNull && current.ParentCli != cli) ||
            current.State is ShellProcessContinuationState.Pending or
                ShellProcessContinuationState.Running)
            return false;

        var owned = current.Flags & ~(uint)
            ShellProcessContinuationFlags.ResourcesClosed;
        // ResourcesClosed describes DOS retirement, not parent receipt.
        // DOS owns exactly-once acknowledgement and may reclaim the record
        // during this call, so Shell must neither premark nor write afterward.
        return platform.TryReleaseShellContinuation(cli, continuation, owned);
    }
}

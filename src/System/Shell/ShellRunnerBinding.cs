using Amiga;
using System.Runtime.InteropServices;

namespace CopperOS.Shell;

public enum ShellRunnerBindingFailure
{
    None, Invalid, AlreadyBound, NoMemory,
}

/// <summary>Public process and Exec memory services used by a Shell runner binding.</summary>
public interface IShellRunnerBindingPlatform : IShellRunnerMemory
{
    APTR CurrentRunnerProcess();
    bool IsRunnerBindingMemory(APTR address, uint size);
}

/// <summary>
/// Owns the active runner's binding in the current Process's Shell-private
/// field. The prior value is restored when the runner is unpublished.
/// </summary>
public static class ShellRunnerBinding
{
    public const uint Size = 28;
    internal const uint Magic = 0x53524244; // SRBD
    internal const uint Version = 1;

#if COPPEROS_NATIVE_SHELL
    [StructLayout(LayoutKind.Sequential, Pack = 2, Size = (int)Size)]
    private struct BindingRecord
    {
        public ShellOwnerHeader Header;
        public APTR Frame;
        public APTR Runner;
        public APTR Previous;
    }
#endif

    internal static unsafe bool TryReadOwner<TPlatform>(ref TPlatform platform, APTR cli,
        out APTR process, out APTR head) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        head = APTR.Null;
        process = platform.CurrentRunnerProcess();
        if (process.IsNull || cli.IsNull || !DosProcessCodec.IsMapped(ref platform, process)) return false;
#if COPPEROS_NATIVE_SHELL
        var owner = (Process*)process.Raw;
        if (owner->CommandLineInterface.Address != cli) return false;
        head = APTR.FromPointer(owner->ShellPrivate);
#else
        if (DosProcessCodec.ReadCommandLineInterface(ref platform, process).Address != cli) return false;
        head = APTR.FromPointer(DosProcessCodec.ReadShellPrivate(ref platform, process));
#endif
        return true;
    }

    /// <summary>Finds the runner belonging to this process and CLI, if any.</summary>
    public static unsafe bool TryFind<TPlatform>(ref TPlatform platform, APTR cli,
        out APTR binding, out APTR frame, out APTR runner)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
        binding = APTR.Null; frame = APTR.Null; runner = APTR.Null;
        if (!TryReadOwner(ref platform, cli, out var process, out var candidate)) return false;
        if (candidate.IsNull || (candidate.Raw & 3) != 0 ||
            !ShellOwnerRecord.IsMapped(ref platform, candidate, Size) ||
            ShellOwnerRecord.ReadTag(ref platform, candidate) != Magic) return true;
        if (!ShellOwnerRecord.Matches(ref platform, candidate, Version, process, cli)) return false;
#if COPPEROS_NATIVE_SHELL
        var record = (BindingRecord*)candidate.Raw;
        if (record->Frame.IsNull) return false;
        frame = record->Frame;
        runner = record->Runner;
#else
        if (platform.ReadUInt32(candidate, 16) == 0) return false;
        frame = APTR.FromPointer(platform.ReadUInt32(candidate, 16));
        runner = APTR.FromPointer(platform.ReadUInt32(candidate, 20));
#endif
        binding = candidate;
        return true;
    }

    internal static unsafe bool TryReadPrevious<TPlatform>(ref TPlatform platform, APTR binding,
        out APTR previous) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        previous = APTR.Null;
#if COPPEROS_NATIVE_SHELL
        var record = (BindingRecord*)binding.Raw;
        if (record->Frame.IsNull) return false;
        previous = record->Previous;
#else
        if (platform.ReadUInt32(binding, 16) == 0) return false;
        previous = APTR.FromPointer(platform.ReadUInt32(binding, 24));
#endif
        return true;
    }

    /// <summary>Publishes one Shell-owned runner for the current process.</summary>
    public static bool TryPublish<TPlatform>(ref TPlatform platform, APTR cli,
        APTR frame, APTR runner) where TPlatform : struct, IShellRunnerBindingPlatform
        => TryPublish(ref platform, cli, frame, runner, out _);

    public static bool TryPublish<TPlatform>(ref TPlatform platform, APTR cli,
        APTR frame, APTR runner, out ShellRunnerBindingFailure failure)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
        failure = ShellRunnerBindingFailure.Invalid;
        if (frame.IsNull || runner.IsNull ||
            !TryFind(ref platform, cli, out var existing, out _, out _))
            return false;
        if (existing.IsNotNull) { failure = ShellRunnerBindingFailure.AlreadyBound; return false; }
        return Publish(ref platform, cli, frame, runner, out failure);
    }

    /// <summary>Pushes a frame-only binding, preserving any enclosing frame.</summary>
    public static bool TryPublishFrame<TPlatform>(ref TPlatform platform, APTR cli,
        APTR frame, out ShellRunnerBindingFailure failure)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
        failure = ShellRunnerBindingFailure.Invalid;
        if (frame.IsNull || frame.Raw > uint.MaxValue - 4 || !platform.IsMapped(frame, 4) ||
            !TryFind(ref platform, cli, out var existing, out var current, out _))
            return false;
        if (existing.IsNotNull && current == frame) { failure = ShellRunnerBindingFailure.None; return true; }
        return Publish(ref platform, cli, frame, APTR.Null, out failure);
    }

    private static unsafe bool Publish<TPlatform>(ref TPlatform platform, APTR cli,
        APTR frame, APTR runner, out ShellRunnerBindingFailure failure)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
        failure = ShellRunnerBindingFailure.Invalid;
        var process = platform.CurrentRunnerProcess();
#if COPPEROS_NATIVE_SHELL
        var owner = (Process*)process.Raw;
        var previous = owner->ShellPrivate;
#else
        var previous = DosProcessCodec.ReadShellPrivate(ref platform, process);
#endif
        var binding = platform.AllocateRunnerMemory(Size);
        if (binding.IsNull || (binding.Raw & 3) != 0 || !ShellOwnerRecord.IsMapped(ref platform, binding, Size))
        {
            if (binding.IsNotNull) platform.FreeRunnerMemory(binding, Size);
            failure = ShellRunnerBindingFailure.NoMemory;
            return false;
        }
        ShellOwnerRecord.Initialize(ref platform, binding, Magic, Version, process, cli);
#if COPPEROS_NATIVE_SHELL
        var record = (BindingRecord*)binding.Raw;
        record->Frame = frame;
        record->Runner = runner;
        record->Previous = APTR.FromPointer(previous);
        owner->ShellPrivate = binding.Raw;
#else
        platform.WriteUInt32(binding, 16, frame.Raw);
        platform.WriteUInt32(binding, 20, runner.Raw);
        platform.WriteUInt32(binding, 24, previous);
        DosProcessCodec.WriteShellPrivate(ref platform, process, binding.Raw);
#endif
        failure = ShellRunnerBindingFailure.None;
        return true;
    }

    /// <summary>Restores the previous Shell-private value and frees the binding.</summary>
    public static bool TryRemove<TPlatform>(ref TPlatform platform, APTR cli,
        APTR frame, APTR runner) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        if (runner.IsNull || !TryFind(ref platform, cli, out var binding, out var foundFrame, out var foundRunner) ||
            binding.IsNull || foundFrame != frame || foundRunner != runner) return false;
        return Remove(ref platform, binding);
    }

    /// <summary>Pops a frame-only binding and restores the previous value.</summary>
    public static bool TryRemoveFrame<TPlatform>(ref TPlatform platform, APTR cli,
        APTR frame) where TPlatform : struct, IShellRunnerBindingPlatform
    {
        if (!TryFind(ref platform, cli, out var binding, out var foundFrame, out var runner) ||
            binding.IsNull || foundFrame != frame || runner.IsNotNull) return false;
        return Remove(ref platform, binding);
    }

    private static unsafe bool Remove<TPlatform>(ref TPlatform platform, APTR binding)
        where TPlatform : struct, IShellRunnerBindingPlatform
    {
        var process = platform.CurrentRunnerProcess();
#if COPPEROS_NATIVE_SHELL
        ((Process*)process.Raw)->ShellPrivate = ((BindingRecord*)binding.Raw)->Previous.Raw;
#else
        var previous = platform.ReadUInt32(binding, 24);
        DosProcessCodec.WriteShellPrivate(ref platform, process, previous);
#endif
        ShellOwnerRecord.Invalidate(ref platform, binding);
        platform.FreeRunnerMemory(binding, Size);
        return true;
    }
}

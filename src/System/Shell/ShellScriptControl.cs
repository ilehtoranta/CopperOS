using Amiga;
using System;
using System.Runtime.InteropServices;

namespace CopperOS.Shell;

/// <summary>Nested block kinds stored in the guest control chain.</summary>
public enum ShellScriptBlockKind : uint
{
    If = 1,
    Skip = 2,
}

/// <summary>State flags for one nested script block.</summary>
[Flags]
public enum ShellScriptBlockFlags : uint
{
    None = 0,
    ConditionFalse = 1,
    ElseSeen = 2,
    Skipping = 4,
    Backward = 8,
}

/// <summary>
/// Fixed-width state for one nested If/Skip block.  Parent is a guest pointer
/// to the previous record, so nested depth is bounded by Shell-owned storage
/// rather than a managed stack.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 28)]
public struct ShellScriptBlockState
{
    public APTR Parent;
    public ShellScriptBlockKind Kind;
    public ShellScriptBlockFlags Flags;
    public uint StartLine;
    public uint StartOffset;
    public uint TargetLine;
    public uint TargetOffset;
}

/// <summary>
/// Encodes and transitions one guest-resident nested script block record.
/// </summary>
public static class ShellScriptControlCodec
{
    public const uint Magic = 0x5343_424C;
    public const uint Version = 1;
    public const uint Size = 36;

#if COPPEROS_NATIVE_SHELL
    [StructLayout(LayoutKind.Sequential, Pack = 2, Size = (int)Size)]
    private struct BlockRecord
    {
        public uint Magic;
        public uint Version;
        public ShellScriptBlockState State;
    }

    private static unsafe BlockRecord* GetRecord(APTR record) => (BlockRecord*)record.Raw;
#endif

    public static unsafe bool Initialize<TPlatform>(
        ref TPlatform platform,
        APTR record,
        in ShellScriptBlockState initial)
        where TPlatform : struct, IShellPlatform
    {
        if (!ValidKind(initial.Kind) || record.IsNull ||
            !platform.IsMapped(record, Size))
            return false;
#if COPPEROS_NATIVE_SHELL
        var block = GetRecord(record);
        block->State = initial;
        block->Version = Version;
        block->Magic = Magic;
#else
        platform.WriteUInt32(record, 0, Magic);
        platform.WriteUInt32(record, 4, Version);
        platform.WriteUInt32(record, 8, initial.Parent.Raw);
        platform.WriteUInt32(record, 12, (uint)initial.Kind);
        platform.WriteUInt32(record, 16, (uint)initial.Flags);
        platform.WriteUInt32(record, 20, initial.StartLine);
        platform.WriteUInt32(record, 24, initial.StartOffset);
        platform.WriteUInt32(record, 28, initial.TargetLine);
        platform.WriteUInt32(record, 32, initial.TargetOffset);
#endif
        return true;
    }

    public static unsafe bool TryRead<TPlatform>(
        ref TPlatform platform,
        APTR record,
        out ShellScriptBlockState state)
        where TPlatform : struct, IShellPlatform
    {
        state = default;
        if (!IsMapped(ref platform, record) || !HasHeader(ref platform, record))
            return false;
#if COPPEROS_NATIVE_SHELL
        state = GetRecord(record)->State;
#else
        state.Parent = APTR.FromPointer(platform.ReadUInt32(record, 8));
        state.Kind = (ShellScriptBlockKind)platform.ReadUInt32(record, 12);
        state.Flags = (ShellScriptBlockFlags)platform.ReadUInt32(record, 16);
        state.StartLine = platform.ReadUInt32(record, 20);
        state.StartOffset = platform.ReadUInt32(record, 24);
        state.TargetLine = platform.ReadUInt32(record, 28);
        state.TargetOffset = platform.ReadUInt32(record, 32);
#endif
        return ValidKind(state.Kind);
    }

    /// <summary>
    /// Scalar view used by the freestanding Shell path.  Keeping the link,
    /// kind, and flags as separate 32-bit results avoids an aggregate
    /// <c>ldobj</c> in the 68k backend while preserving the managed codec API.
    /// </summary>
    public static bool TryReadLink<TPlatform>(
        ref TPlatform platform,
        APTR record,
        out uint parentRaw,
        out ShellScriptBlockKind kind,
        out ShellScriptBlockFlags flags)
        where TPlatform : struct, IShellPlatform
    {
        var ok = TryReadBlockLink(ref platform, record, out var parent, out kind, out flags);
        parentRaw = parent.Raw;
        return ok;
    }

    internal static bool TryReadBlockLink<TPlatform>(ref TPlatform platform, APTR record,
        out APTR parent, out ShellScriptBlockKind kind, out ShellScriptBlockFlags flags)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (IsMapped(ref platform, record))
            return TryReadMappedLink(ref platform, record, out parent, out kind, out flags);
        parent = APTR.Null;
        kind = (ShellScriptBlockKind)0;
        flags = ShellScriptBlockFlags.None;
        return false;
    }

    // The frame owner can prove the entire block is mapped through its allocation header.
    internal static unsafe bool TryReadMappedLink<TPlatform>(ref TPlatform platform, APTR record,
        out APTR parent, out ShellScriptBlockKind kind, out ShellScriptBlockFlags flags)
        where TPlatform : struct, IAmigaGuestMemory
    {
        parent = APTR.Null;
        kind = (ShellScriptBlockKind)0;
        flags = ShellScriptBlockFlags.None;
        if (!HasHeader(ref platform, record)) return false;
#if COPPEROS_NATIVE_SHELL
        var block = GetRecord(record);
        parent = block->State.Parent;
        kind = block->State.Kind;
        flags = block->State.Flags;
#else
        parent = ReadMappedParent(ref platform, record);
        kind = (ShellScriptBlockKind)platform.ReadUInt32(record, 12);
        flags = (ShellScriptBlockFlags)platform.ReadUInt32(record, 16);
#endif
        return ValidKind(kind);
    }

    internal static unsafe APTR ReadMappedParent<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IAmigaGuestMemory
    {
#if COPPEROS_NATIVE_SHELL
        return GetRecord(record)->State.Parent;
#else
        return APTR.FromPointer(platform.ReadUInt32(record, 8));
#endif
    }

    public static bool TryReadLinkRaw<TPlatform>(
        ref TPlatform platform,
        uint recordRaw,
        out uint parentRaw,
        out ShellScriptBlockKind kind,
        out ShellScriptBlockFlags flags)
        where TPlatform : struct, IShellPlatform
    {
        return TryReadLink(ref platform,
            APTR.FromPointer(recordRaw), out parentRaw, out kind, out flags);
    }

    public static bool TryToggleElse<TPlatform>(
        ref TPlatform platform,
        APTR record)
        where TPlatform : struct, IShellPlatform =>
        TryToggleElse(ref platform, record, out _, out _);

    internal static bool TryToggleElse<TPlatform>(ref TPlatform platform, APTR record,
        out APTR parent, out ShellScriptBlockFlags flags) where TPlatform : struct, IShellPlatform
    {
        if (!TryReadBlockLink(ref platform, record, out parent, out var kind, out flags) ||
            kind != ShellScriptBlockKind.If || (flags & ShellScriptBlockFlags.ElseSeen) != 0)
            return false;
        flags ^= ShellScriptBlockFlags.ConditionFalse | ShellScriptBlockFlags.Skipping;
        flags |= ShellScriptBlockFlags.ElseSeen;
        WriteFlags(ref platform, record, flags);
        return true;
    }

    public static bool TrySetSkipping<TPlatform>(
        ref TPlatform platform,
        APTR record,
        uint skipping)
        where TPlatform : struct, IShellPlatform
    {
        if (skipping > 1 || !TryReadBlockLink(ref platform, record, out _, out _, out var flags))
            return false;
        WriteFlags(ref platform, record, skipping != 0
            ? flags | ShellScriptBlockFlags.Skipping : flags & ~ShellScriptBlockFlags.Skipping);
        return true;
    }

    public static unsafe bool TrySetTarget<TPlatform>(
        ref TPlatform platform,
        APTR record,
        uint line,
        uint offset)
        where TPlatform : struct, IShellPlatform
    {
        if (!TryReadBlockLink(ref platform, record, out _, out _, out _))
            return false;
#if COPPEROS_NATIVE_SHELL
        var block = GetRecord(record);
        block->State.TargetLine = line;
        block->State.TargetOffset = offset;
#else
        platform.WriteUInt32(record, 28, line);
        platform.WriteUInt32(record, 32, offset);
#endif
        return true;
    }

    public static bool TryPop<TPlatform>(
        ref TPlatform platform,
        APTR record,
        out APTR parent)
        where TPlatform : struct, IShellPlatform
    {
        parent = APTR.Null;
        if (!TryReadBlockLink(ref platform, record, out var found, out _, out _))
            return false;
        parent = found;
        return true;
    }

    private static bool ValidKind(ShellScriptBlockKind kind) =>
        kind is ShellScriptBlockKind.If or ShellScriptBlockKind.Skip;

    private static bool IsMapped<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IAmigaGuestMemory => record.IsNotNull && platform.IsMapped(record, Size);

    private static unsafe bool HasHeader<TPlatform>(ref TPlatform platform, APTR record)
        where TPlatform : struct, IAmigaGuestMemory
    {
#if COPPEROS_NATIVE_SHELL
        var block = GetRecord(record);
        return block->Magic == Magic && block->Version == Version;
#else
        return platform.ReadUInt32(record, 0) == Magic && platform.ReadUInt32(record, 4) == Version;
#endif
    }

    private static unsafe void WriteFlags<TPlatform>(ref TPlatform platform, APTR record, ShellScriptBlockFlags flags)
        where TPlatform : struct, IAmigaGuestMemory
    {
#if COPPEROS_NATIVE_SHELL
        GetRecord(record)->State.Flags = flags;
#else
        platform.WriteUInt32(record, 16, (uint)flags);
#endif
    }
}

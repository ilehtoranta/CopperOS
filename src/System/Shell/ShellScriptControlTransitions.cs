using Amiga;

namespace CopperOS.Shell;

/// <summary>
/// Bounded operations that connect a frame to its guest control-record chain.
/// Record allocation and reclamation remain outside this type: the caller
/// supplies a guest slot and owns it after the chain is closed.
/// </summary>
public static class ShellScriptControlTransitions
{
    /// <summary>ENDSKIP is a no-op when no Skip control record is active.</summary>
    public static bool TryEndSkip<TPlatform>(ref TPlatform platform, APTR frame,
        out APTR closedRecord) where TPlatform : struct, IShellPlatform
    {
        closedRecord = APTR.Null;
        if (!ShellScriptFrameCodec.TryReadControlTopAddress(ref platform, frame, out var top)) return false;
        if (top.IsNull) return true;
        if (!ShellScriptControlCodec.TryReadBlockLink(ref platform, top,
                out var parent, out var kind, out _)) return false;
        return kind != ShellScriptBlockKind.Skip || CloseBlock(ref platform, frame, top, parent, out closedRecord);
    }

    public static bool TryOpen<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        APTR record,
        ShellScriptBlockKind kind,
        uint startLine,
        uint startOffset,
        uint conditionFalse)
        where TPlatform : struct, IShellPlatform
    {
        if (record.IsNull || conditionFalse > 1 ||
            !ShellScriptFrameCodec.TryReadValidatedControlTop(ref platform, frame, out var controlTop) ||
            Overlaps(record, ShellScriptControlCodec.Size,
                frame, ShellScriptFrameCodec.Size))
            return false;

        var flags = kind == ShellScriptBlockKind.Skip
            ? ShellScriptBlockFlags.Skipping
            : conditionFalse != 0
                ? ShellScriptBlockFlags.ConditionFalse |
                    ShellScriptBlockFlags.Skipping
                : ShellScriptBlockFlags.None;
        var effectiveSkipping = (flags &
            ShellScriptBlockFlags.Skipping) != 0;
        if (controlTop.IsNotNull)
        {
            if (Overlaps(record, ShellScriptControlCodec.Size,
                    controlTop, ShellScriptControlCodec.Size) ||
                !TryReadSkipping(ref platform, controlTop,
                    out var parentSkipping))
                return false;
            effectiveSkipping |= parentSkipping;
        }

        ShellScriptBlockState block = new()
        {
            Parent = controlTop,
            Kind = kind,
            Flags = flags,
            StartLine = startLine,
            StartOffset = startOffset,
        };
        return ShellScriptControlCodec.Initialize(ref platform, record, in block) &&
            ShellScriptFrameCodec.TrySetControlBranch(ref platform, frame, record,
                BranchFlags(flags, effectiveSkipping), validateContinuations: true);
    }

    public static bool TryElse<TPlatform>(
        ref TPlatform platform,
        APTR frame)
        where TPlatform : struct, IShellPlatform
    {
        if (!ShellScriptFrameCodec.TryReadValidatedControlTop(ref platform, frame,
                out var controlTop) || controlTop.IsNull ||
            !ShellScriptControlCodec.TryToggleElse(
                ref platform, controlTop, out var blockParent, out var blockFlags))
            return false;

        var effectiveSkipping = (blockFlags &
            ShellScriptBlockFlags.Skipping) != 0;
        if (blockParent.IsNotNull)
        {
            if (!TryReadSkipping(ref platform, blockParent,
                    out var parentSkipping))
                return false;
            effectiveSkipping |= parentSkipping;
        }
        return ShellScriptFrameCodec.TryRecordElse(ref platform, frame,
            BranchFlags(blockFlags, effectiveSkipping));
    }

    public static bool TryClose<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        ShellScriptBlockKind expectedKind,
        out APTR closedRecord)
        where TPlatform : struct, IShellPlatform
    {
        closedRecord = APTR.Null;
        if (!ShellScriptFrameCodec.TryReadControlTopAddress(ref platform, frame,
                out var top) || top.IsNull ||
            !ShellScriptControlCodec.TryReadBlockLink(
                ref platform, top, out var parent, out var blockKind, out _) ||
            blockKind != expectedKind)
            return false;
        return CloseBlock(ref platform, frame, top, parent, out closedRecord);
    }

    private static bool CloseBlock<TPlatform>(ref TPlatform platform, APTR frame, APTR top,
        APTR parent, out APTR closedRecord) where TPlatform : struct, IShellPlatform
    {
        closedRecord = APTR.Null;
        var branch = ShellScriptFrameFlags.None;
        if (parent.IsNotNull)
        {
            if (!ShellScriptControlCodec.TryReadBlockLink(
                    ref platform, parent, out var ancestor, out _,
                    out var parentFlags))
                return false;
            if (!TryReadSkipping(ref platform, ancestor, out var skipping))
                return false;
            branch = BranchFlags(parentFlags, skipping || (parentFlags & ShellScriptBlockFlags.Skipping) != 0);
        }

        closedRecord = top;
        return ShellScriptFrameCodec.TrySetControlBranch(ref platform, frame,
            parent, branch, validateContinuations: false);
    }

    private static ShellScriptFrameFlags BranchFlags(ShellScriptBlockFlags flags, bool skipping)
    {
        var branch = skipping ? ShellScriptFrameFlags.Skipping : ShellScriptFrameFlags.None;
        if ((flags & ShellScriptBlockFlags.ConditionFalse) != 0) branch |= ShellScriptFrameFlags.ConditionFalse;
        if ((flags & ShellScriptBlockFlags.ElseSeen) != 0) branch |= ShellScriptFrameFlags.ElseSeen;
        return branch;
    }

    // Each record stores its own branch decision. A true inner IF must not
    // discard a false ancestor when entering, switching, or closing a block.
    private static bool TryReadSkipping<TPlatform>(ref TPlatform platform,
        APTR record, out bool skipping)
        where TPlatform : struct, IShellPlatform
    {
        skipping = false;
        var current = record;
        while (current.IsNotNull)
        {
            if (!ShellScriptControlCodec.TryReadBlockLink(ref platform,
                    current, out var parent, out _, out var flags))
                return false;
            if ((flags & ShellScriptBlockFlags.Skipping) != 0)
                skipping = true;
            current = parent;
        }
        return true;
    }

    private static bool Overlaps(
        APTR first,
        uint firstSize,
        APTR second,
        uint secondSize)
    {
        if (first.Raw > uint.MaxValue - firstSize ||
            second.Raw > uint.MaxValue - secondSize)
            return true;
        return first.Raw < second.Raw + secondSize &&
            second.Raw < first.Raw + firstSize;
    }
}

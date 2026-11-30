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
        if (!ShellScriptFrameCodec.TryReadControlTop(ref platform, frame, out var top)) return false;
        if (top == 0) return true;
        if (!ShellScriptControlCodec.TryReadLinkRaw(ref platform, top,
                out _, out var kind, out _)) return false;
        if (kind != ShellScriptBlockKind.Skip) return true;
        return TryClose(ref platform, frame, ShellScriptBlockKind.Skip, out closedRecord);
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
                !TryReadSkipping(ref platform, controlTop.Raw,
                    out var parentSkipping))
                return false;
            effectiveSkipping |= parentSkipping != 0;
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
                ref platform, controlTop) ||
            !ShellScriptControlCodec.TryReadLink(
                ref platform, controlTop, out var blockParentRaw,
                out _, out var blockFlags))
            return false;

        var effectiveSkipping = (blockFlags &
            ShellScriptBlockFlags.Skipping) != 0;
        var blockParent = APTR.FromPointer(blockParentRaw);
        if (blockParent.IsNotNull)
        {
            if (!TryReadSkipping(ref platform, blockParentRaw,
                    out var parentSkipping))
                return false;
            effectiveSkipping |= parentSkipping != 0;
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
        if (!ShellScriptFrameCodec.TryReadControlTop(ref platform, frame,
                out var controlTopRaw) || controlTopRaw == 0 ||
            !ShellScriptControlCodec.TryReadLinkRaw(
                ref platform, controlTopRaw, out var blockParentRaw,
                out var blockKind, out _ ) ||
            blockKind != expectedKind)
            return false;

        var branch = ShellScriptFrameFlags.None;
        if (blockParentRaw != 0)
        {
            if (!ShellScriptControlCodec.TryReadLinkRaw(
                    ref platform, blockParentRaw, out _, out _,
                    out var parentFlags))
                return false;
            if (!TryReadSkipping(ref platform, blockParentRaw, out var skipping))
                return false;
            branch = BranchFlags(parentFlags, skipping != 0);
        }

        closedRecord = APTR.FromPointer(controlTopRaw);
        return ShellScriptFrameCodec.TrySetControlBranch(ref platform, frame,
            APTR.FromPointer(blockParentRaw), branch, validateContinuations: false);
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
        uint recordRaw, out uint skipping)
        where TPlatform : struct, IShellPlatform
    {
        skipping = 0;
        while (recordRaw != 0)
        {
            if (!ShellScriptControlCodec.TryReadLinkRaw(ref platform,
                    recordRaw, out var parentRaw, out _, out var flags))
                return false;
            if ((flags & ShellScriptBlockFlags.Skipping) != 0)
                skipping = 1;
            recordRaw = parentRaw;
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

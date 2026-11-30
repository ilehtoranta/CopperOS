using Amiga;
#if COPPEROS_NATIVE_SHELL
using System.Runtime.InteropServices;
#endif

namespace CopperOS.Shell;

/// <summary>Owns the control blocks and label records of one Shell frame.</summary>
public static class ShellFrameResources
{
    private const uint HeaderBytes = 16;
    private const uint HeaderMagic = 0x53464f57; // SFOW
    private const uint ControlKind = 1;
    private const uint LabelKind = 2;
    private const uint ContinuationKind = 3;

#if COPPEROS_NATIVE_SHELL
    [StructLayout(LayoutKind.Sequential, Pack = 2, Size = (int)HeaderBytes)]
    private struct ResourceHeader
    {
        public uint Magic;
        public APTR Frame;
        public uint Kind;
        public uint TotalBytes;
    }

    private static unsafe ResourceHeader* GetHeader(APTR allocation) => (ResourceHeader*)allocation.Raw;
#endif

    public static APTR AllocateControl<TMemory>(ref TMemory memory, APTR frame)
        where TMemory : struct, IShellRunnerMemory =>
        Allocate(ref memory, frame, ControlKind, ShellScriptControlCodec.Size, 0, out _);

    public static APTR AllocateLabel<TMemory>(ref TMemory memory, APTR frame,
        uint nameLength, out APTR name) where TMemory : struct, IShellRunnerMemory
    {
        name = APTR.Null;
        if (nameLength == 0 || nameLength > 65_535) return APTR.Null;
        return Allocate(ref memory, frame, LabelKind, ShellScriptLabelCodec.Size,
            nameLength, out name);
    }

    /// <summary>Allocates a continuation and its command text under one frame.</summary>
    public static APTR AllocateContinuation<TMemory>(ref TMemory memory, APTR frame,
        uint commandBytes, out APTR command) where TMemory : struct, IShellRunnerMemory
    {
        command = APTR.Null;
        if (commandBytes > 65_535) return APTR.Null;
        return Allocate(ref memory, frame, ContinuationKind,
            ShellProcessContinuationCodec.Size, commandBytes, out command);
    }

    public static bool IsContinuationOwned<TMemory>(ref TMemory memory, APTR frame, APTR record)
        where TMemory : struct, IShellRunnerMemory =>
        ValidFrame(ref memory, frame) && ValidRecord(ref memory, frame, record, ContinuationKind, out _);

    /// <summary>Frees a detached continuation after its observer has relinquished it.</summary>
    public static bool FreeContinuation<TMemory>(ref TMemory memory, APTR frame, APTR record)
        where TMemory : struct, IShellRunnerMemory =>
        ValidFrame(ref memory, frame) && Free(ref memory, frame, record, ContinuationKind);

    public static bool FreeControl<TMemory>(ref TMemory memory, APTR frame, APTR record)
        where TMemory : struct, IShellRunnerMemory =>
        Free(ref memory, frame, record, ControlKind);

    public static bool FreeLabel<TMemory>(ref TMemory memory, APTR frame, APTR record)
        where TMemory : struct, IShellRunnerMemory =>
        Free(ref memory, frame, record, LabelKind);

    /// <summary>Checks both lists before the caller detaches the frame.</summary>
    public static bool CanRelease<TMemory>(ref TMemory memory, APTR frame)
        where TMemory : struct, IShellRunnerMemory =>
        TryReadReleasableHeads(ref memory, frame, out _, out _);

    private static bool TryReadReleasableHeads<TMemory>(ref TMemory memory, APTR frame,
        out APTR controlTop, out APTR labelTop) where TMemory : struct, IShellRunnerMemory
    {
        controlTop = APTR.Null;
        labelTop = APTR.Null;
        if (!ValidFrame(ref memory, frame)) return false;
        ShellScriptFrameCodec.ReadResourceHeads(ref memory, frame,
            out controlTop, out labelTop, out var expectedLabels);
        var control = controlTop;
        var fast = control;
        while (control.IsNotNull)
        {
            if (!TryNextControl(ref memory, frame, control, out control) ||
                !TryNextControl(ref memory, frame, fast, out fast) ||
                !TryNextControl(ref memory, frame, fast, out fast) ||
                (control.IsNotNull && control == fast)) return false;
        }
        var labels = labelTop;
        var count = 0u;
        fast = labels;
        while (labels.IsNotNull)
        {
            if (count == expectedLabels ||
                !TryNextLabel(ref memory, frame, labels, out labels) ||
                !TryNextLabel(ref memory, frame, fast, out fast) ||
                !TryNextLabel(ref memory, frame, fast, out fast) ||
                (labels.IsNotNull && labels == fast)) return false;
            count++;
        }
        return count == expectedLabels;
    }

    private static bool TryNextControl<TMemory>(ref TMemory memory, APTR frame,
        APTR record, out APTR next) where TMemory : struct, IShellRunnerMemory
    {
        next = APTR.Null;
        return record.IsNull ||
            (ValidRecord(ref memory, frame, record, ControlKind, out _) &&
                ShellScriptControlCodec.TryReadMappedLink(ref memory, record, out next, out _, out _));
    }

    private static bool TryNextLabel<TMemory>(ref TMemory memory, APTR frame,
        APTR record, out APTR next) where TMemory : struct, IShellRunnerMemory
    {
        next = APTR.Null;
        return record.IsNull ||
            (ValidRecord(ref memory, frame, record, LabelKind, out var total) &&
                ShellScriptLabelCodec.TryReadMappedOwnedLink(ref memory, record,
                    total - HeaderBytes - ShellScriptLabelCodec.Size, out next));
    }

    /// <summary>Detaches and frees all remaining frame-owned blocks and labels.</summary>
    public static bool Release<TMemory>(ref TMemory memory, APTR frame)
        where TMemory : struct, IShellRunnerMemory
    {
        if (!TryReadReleasableHeads(ref memory, frame, out var control, out var labels)) return false;
        ShellScriptFrameCodec.ClearResourceHeads(ref memory, frame);
        while (control.IsNotNull)
        {
            var record = control;
            control = ShellScriptControlCodec.ReadMappedParent(ref memory, record);
            if (!FreeControl(ref memory, frame, record)) return false;
        }
        while (labels.IsNotNull)
        {
            var record = labels;
            labels = ShellScriptLabelCodec.ReadMappedParent(ref memory, record);
            if (!FreeLabel(ref memory, frame, record)) return false;
        }
        return true;
    }

    private static unsafe APTR Allocate<TMemory>(ref TMemory memory, APTR frame, uint kind,
        uint recordBytes, uint extraBytes, out APTR extra)
        where TMemory : struct, IShellRunnerMemory
    {
        extra = APTR.Null;
        if (!ValidFrame(ref memory, frame) || extraBytes > uint.MaxValue - HeaderBytes - recordBytes)
            return APTR.Null;
        var total = HeaderBytes + recordBytes + extraBytes;
        var allocation = memory.AllocateRunnerMemory(total);
        if (allocation.IsNull || (allocation.Raw & 3) != 0 || allocation.Raw > uint.MaxValue - total ||
            !memory.IsMapped(allocation, total))
        {
            if (allocation.IsNotNull) memory.FreeRunnerMemory(allocation, total);
            return APTR.Null;
        }
        memory.Clear(allocation, total);
#if COPPEROS_NATIVE_SHELL
        var header = GetHeader(allocation);
        header->Frame = frame;
        header->Kind = kind;
        header->TotalBytes = total;
        header->Magic = HeaderMagic;
#else
        memory.WriteUInt32(allocation, 0, HeaderMagic);
        memory.WriteUInt32(allocation, 4, frame.Raw);
        memory.WriteUInt32(allocation, 8, kind);
        memory.WriteUInt32(allocation, 12, total);
#endif
        var record = APTR.FromPointer(allocation.Raw + HeaderBytes);
        if (extraBytes != 0) extra = APTR.FromPointer(record.Raw + recordBytes);
        return record;
    }

    private static unsafe bool Free<TMemory>(ref TMemory memory, APTR frame, APTR record, uint kind)
        where TMemory : struct, IShellRunnerMemory
    {
        if (!ValidRecord(ref memory, frame, record, kind, out var total)) return false;
        var allocation = APTR.FromPointer(record.Raw - HeaderBytes);
#if COPPEROS_NATIVE_SHELL
        GetHeader(allocation)->Magic = 0;
#else
        memory.WriteUInt32(allocation, 0, 0);
#endif
        memory.FreeRunnerMemory(allocation, total);
        return true;
    }

    private static bool ValidFrame<TMemory>(ref TMemory memory, APTR frame)
        where TMemory : struct, IShellRunnerMemory =>
        frame.Raw <= uint.MaxValue - ShellScriptFrameCodec.Size &&
        ShellScriptFrameCodec.HasHeader(ref memory, frame);

    private static unsafe bool ValidRecord<TMemory>(ref TMemory memory, APTR frame, APTR record,
        uint kind, out uint total) where TMemory : struct, IShellRunnerMemory
    {
        total = 0;
        if (record.Raw < HeaderBytes || (record.Raw & 3) != 0) return false;
        var allocation = APTR.FromPointer(record.Raw - HeaderBytes);
        if (!memory.IsMapped(allocation, HeaderBytes)) return false;
#if COPPEROS_NATIVE_SHELL
        var header = GetHeader(allocation);
        if (header->Magic != HeaderMagic || header->Frame != frame || header->Kind != kind) return false;
        total = header->TotalBytes;
#else
        if (memory.ReadUInt32(allocation, 0) != HeaderMagic ||
            memory.ReadUInt32(allocation, 4) != frame.Raw || memory.ReadUInt32(allocation, 8) != kind) return false;
        total = memory.ReadUInt32(allocation, 12);
#endif
        var minimum = HeaderBytes + (kind == ControlKind ? ShellScriptControlCodec.Size :
            kind == LabelKind ? ShellScriptLabelCodec.Size : ShellProcessContinuationCodec.Size);
        return total >= minimum && (kind != ControlKind || total == minimum) &&
            (kind == ControlKind || total <= minimum + 65_535) && allocation.Raw <= uint.MaxValue - total &&
            memory.IsMapped(allocation, total);
    }
}

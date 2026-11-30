using Amiga;
using CopperSharp.Compiler;
using CopperSharp.Sdk.Amiga;
using CopperStart.Dos;
using System.Runtime.InteropServices;

namespace CopperOS.Shell.Dos;

/// <summary>Owns public background-child observations for one Shell process.</summary>
internal static unsafe class PublicShellContinuationCore
{
    private const uint Magic = 0x53434f57; // SCOW
    private const uint MaximumEntries = 4096;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct ContinuationOwner
    {
        public APTR Next;
        public APTR Record;
        public APTR Cli;
        public uint Done;
        public int Result;
        public int IoError;
        public uint Attached;
        public uint Marker;
        public fixed byte Name[(int)PublicShellTaskIdentity.NameBytes];
        public APTR OwnedFrame;
    }

    private static uint Bytes => (uint)sizeof(ContinuationOwner);

    public static bool Prepare(ref DosShellNativePlatform shell, APTR cli, APTR record,
        out APTR owner, out APTR reservation, out DOS.Error failure)
    {
        owner = APTR.Null;
        reservation = APTR.Null;
        failure = DOS.Error.ObjectWrongType;
        if (!ShellProcessState.TryGetContinuationHead(ref shell, cli, out var present, out var head) ||
            !present || !ShellProcessContinuationCodec.TryRead(ref shell, record, out var value) ||
            (value.ParentCli.IsNotNull && value.ParentCli != cli) ||
            value.State != ShellProcessContinuationState.Running ||
            (value.Flags & (uint)ShellProcessContinuationFlags.ResourcesClosed) != 0 ||
            !Find(ref shell, cli, record, out _, out var existing) || existing.IsNotNull)
            return false;
        var ownedFrame = APTR.Null;
        if ((value.Flags & (uint)ShellProcessContinuationFlags.RecordOwned) != 0 &&
            (!shell.TryFindFrame(cli, out ownedFrame) ||
             !ShellFrameResources.IsContinuationOwned(ref shell, ownedFrame, record))) return false;
        var node = APTR.FromPointer(global::Amiga.Exec.AllocMem(Bytes,
            global::Amiga.Exec.MemoryFlags.Public | global::Amiga.Exec.MemoryFlags.Clear));
        if (node.IsNull) { failure = DOS.Error.NoFreeStore; return false; }
        if (!PublicShellTaskIdentity.TryReserve(node, TaskName(node), PublicShellTaskIdentity.NameBytes, out reservation))
        {
            global::Amiga.Exec.FreeMem(node.Raw, Bytes);
            failure = DOS.Error.NoFreeStore;
            return false;
        }
        var entry = (ContinuationOwner*)node.Raw;
        entry->Next = head;
        entry->Record = record;
        entry->Cli = cli;
        entry->Attached = 1;
        entry->Marker = Magic;
        entry->OwnedFrame = ownedFrame;
        if (!ShellProcessState.TrySetContinuationHead(ref shell, cli, node))
        {
            PublicShellTaskIdentity.Release(reservation);
            global::Amiga.Exec.FreeMem(node.Raw, Bytes);
            reservation = APTR.Null;
            return false;
        }
        owner = node;
        failure = DOS.Error.None;
        return true;
    }

    public static APTR TaskName(APTR owner) => APTR.FromPointer((uint)((ContinuationOwner*)owner.Raw)->Name);

    /// <summary>Rolls back publication while no child can access the owner.</summary>
    public static bool AbortLaunch(ref DosShellNativePlatform shell, APTR cli,
        APTR owner, APTR reservation)
    {
        if (!Unlink(ref shell, cli, owner)) return false;
        PublicShellTaskIdentity.Release(reservation);
        global::Amiga.Exec.FreeMem(owner.Raw, Bytes);
        return true;
    }

    /// <summary>Publishes the worker outcome after its Shell resources are released.</summary>
    public static void Complete(APTR owner, int result, int ioError)
    {
        if (owner.IsNull) return;
        var entry = (ContinuationOwner*)owner.Raw;
        global::Amiga.Exec.Forbid();
        entry->Result = result;
        entry->IoError = ioError;
        entry->Done = 1;
        var detached = entry->Attached == 0;
        if (detached) entry->Marker = 0;
        global::Amiga.Exec.Permit();
        if (detached) global::Amiga.Exec.FreeMem(owner.Raw, Bytes);
    }

    public static bool Poll(ref DosShellNativePlatform shell, APTR cli, APTR record,
        out bool found, out ShellProcessContinuationState state, out int result, out int ioError)
    {
        found = false;
        state = ShellProcessContinuationState.Failed;
        result = (int)ShellCommandResult.Error;
        ioError = 0;
        if (!Find(ref shell, cli, record, out _, out var owner)) return false;
        if (owner.IsNull) return true;
        found = true;
        var entry = (ContinuationOwner*)owner.Raw;
        global::Amiga.Exec.Forbid();
        var done = entry->Done != 0;
        var live = done && global::Amiga.Exec.FindTask(CString.FromPointer(TaskName(owner).Raw)).IsNotNull;
        if (done && !live)
        {
            result = entry->Result;
            ioError = entry->IoError;
        }
        global::Amiga.Exec.Permit();
        if (!done || live)
        {
            state = ShellProcessContinuationState.Running;
            result = 0;
            return true;
        }
        if (!ShellProcessContinuationCodec.TryRead(ref shell, record, out var current) ||
            !ShellProcessContinuationCodec.TrySetFlags(ref shell, record,
                (ShellProcessContinuationFlags)(current.Flags | (uint)ShellProcessContinuationFlags.ResourcesClosed)))
            return false;
        state = ShellProcessContinuationState.Completed;
        return true;
    }

    public static bool Release(ref DosShellNativePlatform shell, APTR cli, APTR record, uint flags,
        out bool found)
    {
        found = false;
        if (!Find(ref shell, cli, record, out _, out var owner)) return false;
        if (owner.IsNull) return true;
        found = true;
        if (!Poll(ref shell, cli, record, out var observed, out var state, out var result, out _) ||
            !observed || state != ShellProcessContinuationState.Completed ||
            !ShellProcessContinuationCodec.TryRead(ref shell, record, out var current) ||
            current.State is ShellProcessContinuationState.Pending or ShellProcessContinuationState.Running ||
            current.State != ShellProcessContinuationState.Completed || current.Result != result ||
            (current.Flags & (uint)ShellProcessContinuationFlags.ResourcesClosed) == 0 ||
            flags != (current.Flags & ~(uint)ShellProcessContinuationFlags.ResourcesClosed) ||
            !CanFreeOwnedRecord(ref shell, owner) ||
            !Unlink(ref shell, cli, owner)) return false;
        if (!FreeOwnedRecord(ref shell, owner)) return false;
        ((ContinuationOwner*)owner.Raw)->Marker = 0;
        global::Amiga.Exec.FreeMem(owner.Raw, Bytes);
        return true;
    }

    /// <summary>Detaches the parent; the worker releases any still-live owner.</summary>
    public static bool DetachAll(ref DosShellNativePlatform shell, APTR cli)
    {
        if (!ShellProcessState.TryGetContinuationHead(ref shell, cli, out var present, out var head) || !present)
            return false;
        if (!CanDetachChain(ref shell, cli, head)) return false;
        if (!ShellProcessState.TrySetContinuationHead(ref shell, cli, APTR.Null)) return false;
        var current = head;
        while (current.IsNotNull)
        {
            var next = ((ContinuationOwner*)current.Raw)->Next;
            if (!DetachOwner(ref shell, current)) return false;
            current = next;
        }
        return true;
    }

    /// <summary>Detaches one abandoned frame and releases its owned record.</summary>
    public static bool Detach(ref DosShellNativePlatform shell, APTR cli, APTR record)
    {
        if (!Find(ref shell, cli, record, out _, out var owner) || owner.IsNull ||
            !CanFreeOwnedRecord(ref shell, owner) ||
            !Unlink(ref shell, cli, owner)) return false;
        return DetachOwner(ref shell, owner);
    }

    private static bool DetachOwner(ref DosShellNativePlatform shell, APTR owner)
    {
        if (!FreeOwnedRecord(ref shell, owner)) return false;
        var entry = (ContinuationOwner*)owner.Raw;
        global::Amiga.Exec.Forbid();
        entry->Attached = 0;
        var done = entry->Done != 0;
        if (done) entry->Marker = 0;
        global::Amiga.Exec.Permit();
        if (done) global::Amiga.Exec.FreeMem(owner.Raw, Bytes);
        return true;
    }

    /// <summary>Detaches owned observations even if their pending-frame publication failed.</summary>
    public static bool DetachFrame(ref DosShellNativePlatform shell, APTR cli, APTR frame)
    {
        if (frame.IsNull || !ShellProcessState.TryGetContinuationHead(ref shell, cli,
                out var present, out var current)) return false;
        if (!present) return true;
        if (!CanDetachChain(ref shell, cli, current)) return false;
        if (!ShellProcessState.TryGetContinuationHead(ref shell, cli, out present, out current) || !present)
            return false;
        while (current.IsNotNull)
        {
            var entry = (ContinuationOwner*)current.Raw;
            var next = entry->Next;
            if (entry->OwnedFrame == frame && !Detach(ref shell, cli, entry->Record)) return false;
            current = next;
        }
        return true;
    }

    // Validate the complete chain, including other frames, before unlinking.
    private static bool CanDetachChain(ref DosShellNativePlatform shell, APTR cli, APTR head)
    {
        var current = head;
        for (var count = 0u; current.IsNotNull; count++)
        {
            if (count == MaximumEntries || !Valid(ref shell, cli, current) ||
                !CanFreeOwnedRecord(ref shell, current)) return false;
            current = ((ContinuationOwner*)current.Raw)->Next;
        }
        return true;
    }

    private static bool Find(ref DosShellNativePlatform shell, APTR cli, APTR record,
        out APTR previous, out APTR found)
    {
        previous = APTR.Null;
        found = APTR.Null;
        if (record.IsNull || !ShellProcessState.TryGetContinuationHead(ref shell, cli, out _, out var current))
            return false;
        for (var count = 0u; current.IsNotNull; count++)
        {
            if (count == MaximumEntries || !Valid(ref shell, cli, current)) return false;
            var entry = (ContinuationOwner*)current.Raw;
            if (entry->Record == record) { found = current; return true; }
            previous = current;
            current = entry->Next;
        }
        return true;
    }

    private static bool Unlink(ref DosShellNativePlatform shell, APTR cli, APTR owner)
    {
        var entry = (ContinuationOwner*)owner.Raw;
        if (owner.IsNull || !Valid(ref shell, cli, owner) ||
            !Find(ref shell, cli, entry->Record, out var previous, out var found) ||
            found != owner) return false;
        var next = entry->Next;
        if (previous.IsNull) return ShellProcessState.TrySetContinuationHead(ref shell, cli, next);
        ((ContinuationOwner*)previous.Raw)->Next = next;
        return true;
    }

    private static bool Valid(ref DosShellNativePlatform shell, APTR cli, APTR owner) =>
        owner.IsNotNull && (owner.Raw & 3) == 0 && owner.Raw <= uint.MaxValue - Bytes &&
        shell.IsRunnerBindingMemory(owner, Bytes) && ((ContinuationOwner*)owner.Raw)->Marker == Magic &&
        ((ContinuationOwner*)owner.Raw)->Cli == cli && ((ContinuationOwner*)owner.Raw)->Attached == 1;

    private static bool CanFreeOwnedRecord(ref DosShellNativePlatform shell, APTR owner)
    {
        var entry = (ContinuationOwner*)owner.Raw;
        var frame = entry->OwnedFrame;
        return frame.IsNull || ShellFrameResources.IsContinuationOwned(ref shell, frame, entry->Record);
    }

    private static bool FreeOwnedRecord(ref DosShellNativePlatform shell, APTR owner)
    {
        var entry = (ContinuationOwner*)owner.Raw;
        var frame = entry->OwnedFrame;
        return frame.IsNull || ShellFrameResources.FreeContinuation(ref shell, frame, entry->Record);
    }
}

[AmigaLibrary("dos.library::shell-continuation", AmigaLibraryBasePolicy.CallerProvided)]
internal static class PublicShellContinuationDosVectors
{
    [AmigaLvo(DosLvo.Delay)]
    internal static extern void Delay([M68kRegister(M68kRegister.A6)] APTR dos,
        [M68kRegister(M68kRegister.D1)] uint ticks);
}

using Amiga;
using CopperStart.Dos;
using System.Runtime.InteropServices;

namespace CopperOS.Shell.Dos;

/// <summary>Shares Shell-owned stream handles across background descendants.</summary>
internal static class PublicShellStreamLeaseCore
{
    private const uint Magic = 0x534C5345; // SLSE
    private const uint Bytes = 12;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct StreamLease
    {
        public uint Marker;
        public uint References;
        public BPTR Handle;
    }

    public static bool TryPrepare(APTR dos, APTR cli, BPTR input, BPTR output,
        BPTR error, uint owned, out ShellStreamLeases leases, out uint created,
        out uint retained, out DOS.Error failure)
    {
        leases = default; created = 0; retained = 0; failure = DOS.Error.ObjectWrongType;
        var shell = new DosShellNativePlatform(APTR.Null);
        if ((owned & ~7u) != 0 ||
            ((owned & 1) != 0 && input.IsNull) ||
            ((owned & 2) != 0 && output.IsNull) ||
            ((owned & 4) != 0 && error.IsNull) ||
            ((owned & 3) == 3 && input == output) ||
            ((owned & 5) == 5 && input == error) ||
            ((owned & 6) == 6 && output == error) ||
            !ShellProcessState.TryGetStreamLeases(ref shell, cli, out var parent))
            return false;
        var memory = new CopperSharpNativeDosPlatform();
        if (!ValidOptional(ref memory, parent.Input) || !ValidOptional(ref memory, parent.Output) ||
            !ValidOptional(ref memory, parent.Error)) return false;
        // Establish every owned lease before the first lookup so that a
        // borrowed handle can share an owned lease in any of the three slots.
        if (!TryCreate(input, owned, 1, out leases.Input, ref created) ||
            !TryCreate(output, owned, 2, out leases.Output, ref created) ||
            !TryCreate(error, owned, 4, out leases.Error, ref created))
            goto noMemory;
        if (!TryBorrow(ref memory, input, ref leases.Input, in leases, in parent, 1, ref retained) ||
            !TryBorrow(ref memory, output, ref leases.Output, in leases, in parent, 2, ref retained) ||
            !TryBorrow(ref memory, error, ref leases.Error, in leases, in parent, 4, ref retained))
            goto abort;
        failure = DOS.Error.None;
        return true;

    noMemory:
        failure = DOS.Error.NoFreeStore;
    abort:
        Abort(dos, in leases, created, retained);
        return false;
    }

    // New leases still belong to the caller until process creation succeeds.
    public static void Abort(APTR dos, in ShellStreamLeases leases, uint created, uint retained)
    {
        if ((retained & 4) != 0) ReleaseOne(dos, leases.Error);
        if ((retained & 2) != 0) ReleaseOne(dos, leases.Output);
        if ((retained & 1) != 0) ReleaseOne(dos, leases.Input);
        if ((created & 4) != 0) FreeNew(leases.Error);
        if ((created & 2) != 0) FreeNew(leases.Output);
        if ((created & 1) != 0) FreeNew(leases.Input);
    }

    public static void Release(APTR dos, in ShellStreamLeases leases)
    {
        if (leases.Error.IsNotNull && leases.Error != leases.Output && leases.Error != leases.Input)
            ReleaseOne(dos, leases.Error);
        if (leases.Output.IsNotNull && leases.Output != leases.Input) ReleaseOne(dos, leases.Output);
        if (leases.Input.IsNotNull) ReleaseOne(dos, leases.Input);
    }

    private static unsafe bool TryCreate(BPTR handle, uint owned, uint bit, out APTR lease,
        ref uint created)
    {
        lease = APTR.Null;
        if ((owned & bit) == 0) return true;
        lease = APTR.FromPointer(global::Amiga.Exec.AllocMem(Bytes, global::Amiga.Exec.MemoryFlags.Public));
        if (lease.IsNull) return false;
        var record = (StreamLease*)lease.Raw;
        record->References = 1;
        record->Handle = handle;
        record->Marker = Magic;
        created |= bit;
        return true;
    }

    private static void FreeNew(APTR lease)
    { if (lease.IsNotNull) global::Amiga.Exec.FreeMem(lease.Raw, Bytes); }

    private static bool ValidOptional(ref CopperSharpNativeDosPlatform memory, APTR lease) =>
        lease.IsNull || IsValid(ref memory, lease);

    private static unsafe bool IsValid(ref CopperSharpNativeDosPlatform memory, APTR lease)
    {
        var record = (StreamLease*)lease.Raw;
        return lease.IsNotNull && (lease.Raw & 3) == 0 && lease.Raw <= uint.MaxValue - Bytes &&
            memory.IsMapped(lease, Bytes) && global::Amiga.Exec.TypeOfMem(lease) != 0 &&
            global::Amiga.Exec.TypeOfMem(APTR.FromPointer(lease.Raw + Bytes - 4)) != 0 &&
            record->Marker == Magic && record->References != 0;
    }

    private static APTR FindIn(BPTR handle, in ShellStreamLeases leases)
    {
        if (Matches(leases.Input, handle)) return leases.Input;
        if (Matches(leases.Output, handle)) return leases.Output;
        if (Matches(leases.Error, handle)) return leases.Error;
        return APTR.Null;
    }

    private static unsafe bool Matches(APTR lease, BPTR handle) =>
        lease.IsNotNull && ((StreamLease*)lease.Raw)->Handle == handle;

    private static unsafe bool TryBorrow(ref CopperSharpNativeDosPlatform memory, BPTR handle,
        ref APTR lease, in ShellStreamLeases leases, in ShellStreamLeases parent, uint bit,
        ref uint retained)
    {
        if (lease.IsNotNull || handle.IsNull) return true;
        // A lease already selected for the child is newly owned or was
        // retained by an earlier slot. Each process holds one reference.
        lease = FindIn(handle, in leases);
        if (lease.IsNotNull) return true;
        lease = FindIn(handle, in parent);
        if (lease.IsNull) return true;
        var record = (StreamLease*)lease.Raw;
        global::Amiga.Exec.Forbid();
        var valid = IsValid(ref memory, lease) && record->References != uint.MaxValue;
        if (valid) record->References++;
        global::Amiga.Exec.Permit();
        if (valid) retained |= bit;
        return valid;
    }

    private static unsafe void ReleaseOne(APTR dos, APTR lease)
    {
        var memory = new CopperSharpNativeDosPlatform();
        var record = (StreamLease*)lease.Raw;
        var handle = BPTR.Null;
        global::Amiga.Exec.Forbid();
        if (IsValid(ref memory, lease) && --record->References == 0)
        {
            handle = record->Handle;
            record->Marker = 0;
        }
        global::Amiga.Exec.Permit();
        if (handle.IsNotNull)
        {
            _ = PublicShellFileServices.Close(dos, handle);
            global::Amiga.Exec.FreeMem(lease.Raw, Bytes);
        }
    }
}

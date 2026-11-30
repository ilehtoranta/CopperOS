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
        if ((owned & 1) != 0)
        {
            leases.Input = New(input);
            if (leases.Input.IsNull) goto noMemory;
            created |= 1;
        }
        if ((owned & 2) != 0)
        {
            leases.Output = New(output);
            if (leases.Output.IsNull) goto noMemory;
            created |= 2;
        }
        if ((owned & 4) != 0)
        {
            leases.Error = New(error);
            if (leases.Error.IsNull) goto noMemory;
            created |= 4;
        }
        if (leases.Input.IsNull) leases.Input = Find(input, in leases, in parent);
        if (leases.Output.IsNull) leases.Output = Find(output, in leases, in parent);
        if (leases.Error.IsNull) leases.Error = Find(error, in leases, in parent);
        if (!TryRetain(ref memory, leases.Input, in leases, created, 1, ref retained) ||
            (leases.Output != leases.Input &&
                !TryRetain(ref memory, leases.Output, in leases, created, 2, ref retained)) ||
            (leases.Error != leases.Input && leases.Error != leases.Output &&
                !TryRetain(ref memory, leases.Error, in leases, created, 4, ref retained)))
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

    private static unsafe APTR New(BPTR handle)
    {
        var lease = APTR.FromPointer(global::Amiga.Exec.AllocMem(Bytes, global::Amiga.Exec.MemoryFlags.Public));
        if (lease.IsNull) return lease;
        var record = (StreamLease*)lease.Raw;
        record->References = 1;
        record->Handle = handle;
        record->Marker = Magic;
        return lease;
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

    private static APTR Find(BPTR handle, in ShellStreamLeases first, in ShellStreamLeases second)
    {
        if (handle.IsNull) return APTR.Null;
        var lease = FindIn(handle, in first);
        if (lease.IsNotNull) return lease;
        return FindIn(handle, in second);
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

    private static bool IsCreated(APTR lease, in ShellStreamLeases leases, uint created) =>
        ((created & 1) != 0 && lease == leases.Input) ||
        ((created & 2) != 0 && lease == leases.Output) ||
        ((created & 4) != 0 && lease == leases.Error);

    private static unsafe bool TryRetain(ref CopperSharpNativeDosPlatform memory, APTR lease,
        in ShellStreamLeases leases, uint created, uint bit, ref uint retained)
    {
        if (lease.IsNull || IsCreated(lease, in leases, created)) return true;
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

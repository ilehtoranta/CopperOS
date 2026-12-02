using Amiga;

namespace CopperOS.Shell.Dos;

/// <summary>Reserves a task name across both sides of a Shell child lifetime.</summary>
internal static class PublicShellTaskIdentity
{
    // The owner address is retained while the parent can poll. The MemList
    // address remains reserved until the child is removed by Exec. Including
    // both prevents a recycled address from identifying a different child
    // whether the parent detaches first or the child exits first.
    private const string Prefix = "CopperOS-cont-";
    private const int PrefixBytes = 14;
    private const int HexDigits = 8;
    public const uint NameBytes = PrefixBytes + 2 * HexDigits + 2;

    /// <summary>
    /// Reserves a name in caller-owned storage and returns an unattached
    /// MemList. The caller must keep <paramref name="owner"/> allocated until
    /// it stops polling, and must either attach or release the returned list.
    /// </summary>
    public static unsafe bool TryReserve(APTR owner, APTR name, uint capacity, out APTR reservation)
    {
        reservation = APTR.Null;
        if (owner.IsNull || name.IsNull || capacity < NameBytes ||
            name.Raw > uint.MaxValue - NameBytes) return false;
        MemList template = default;
        template.NumberOfEntries = 1;
        template.FirstEntry.AddressOrRequirements = APTR.FromPointer((uint)global::Amiga.Exec.MemoryFlags.Public);
        template.FirstEntry.Length = 4;
        var list = global::Amiga.Exec.AllocEntry(APTR.FromPointer((uint)&template));
        // AllocEntry reports failure with bit 31 set, not only a null pointer.
        if (list.IsNull || (list.Raw & 0x80000000u) != 0) return false;
        var prefix = APTR.FromPointer(CString.ToUInt32(Prefix));
        global::Amiga.Exec.CopyMem(prefix, name, PrefixBytes);
        var separator = (byte*)name.Raw + PrefixBytes + HexDigits;
        WriteHex(separator, owner.Raw);
        *separator = (byte)'-';
        var end = separator + 1 + HexDigits;
        WriteHex(end, list.Raw);
        *end = 0;
        reservation = list;
        return true;
    }

    /// <summary>
    /// Transfers an unattached reservation to a child that is still blocked
    /// awaiting its startup message. Exec frees it when that task is removed.
    /// </summary>
    public static unsafe void Attach(APTR child, APTR reservation)
    {
        global::Amiga.Exec.Forbid();
        global::Amiga.Exec.AddHead(APTR.FromPointer((uint)&((Amiga.Task*)child.Raw)->MemoryEntries), reservation);
        global::Amiga.Exec.Permit();
    }

    /// <summary>Releases an unattached reservation after a failed launch.</summary>
    public static void Release(APTR reservation)
    {
        if (reservation.IsNotNull) global::Amiga.Exec.FreeEntry(reservation);
    }

    /// <summary>Recognizes the complete reserved-name format on a Shell child.</summary>
    public static unsafe bool IsReservedName(APTR name)
    {
        var suffix = ShellCString.SkipPrefix(name, Prefix);
        return suffix != null && IsHexField(suffix) && suffix[HexDigits] == (byte)'-' &&
            IsHexField(suffix + HexDigits + 1) && suffix[2 * HexDigits + 1] == 0;
    }

    private static unsafe bool IsHexField(byte* text)
    {
        for (var i = 0; i < HexDigits; i++)
        {
            var value = (uint)*text++;
            if (unchecked(value - (uint)'0') > 9 && unchecked(value - (uint)'A') > 5)
                return false;
        }
        return true;
    }

    private static unsafe void WriteHex(byte* end, uint value)
    {
        for (var i = 0; i < HexDigits; i++)
        {
            var digit = value & 15;
            *--end = (byte)(digit < 10 ? '0' + digit : 'A' + digit - 10);
            value >>= 4;
        }
    }
}

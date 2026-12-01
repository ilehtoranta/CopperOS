using Amiga;
using CopperSharp.Sdk.Amiga;
using CopperStart.Dos;
using System.Runtime.InteropServices;

namespace CopperOS.Shell.Dos;

/// <summary>Provides a DOS-owned image for a child when its caller is not permanent.</summary>
internal static class PublicShellImageLease
{
    // The package gate branches over this fixed header. Its digest covers the
    // complete pre-packaging HUNK, including relocation records.
    private const int DigestWords = 8;
    private const uint HeaderBranch = 0x6000002a;
    private const uint HeaderMagic = 0x43534846;
    private const uint HeaderVersion = 1;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private unsafe struct PackageHeader
    {
        public uint Branch;
        public uint Magic;
        public uint Version;
        public fixed uint Digest[DigestWords];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct PackageSegment
    {
        public DosHunkSegmentHeader Segment;
        public PackageHeader Package;
    }

    /// <summary>
    /// Returns a null image for a permanent Shell, or a matching LoadSeg image
    /// whose ownership can be transferred to CreateNewProc. The installed disk
    /// file is checked against the running package before it is executed.
    /// </summary>
    public static unsafe bool Prepare(ref CopperSharpNativeDosPlatform memory, APTR dos,
        APTR task, APTR entry, out BPTR image)
    {
        image = BPTR.Null;
        if (IsPermanentShell(ref memory, dos, entry)) return true;
        var running = RunningImage(ref memory, task, entry);
        if (ReadPackageHeader(ref memory, running) == null)
        {
            PublicShellFileServices.SetError(dos, DOS.Error.InvalidResidentLibrary);
            return false;
        }
        var loaded = NativeForegroundDosVectors.LoadSeg(dos, Text("L:Shell-Seg"));
        if (loaded.IsNull) return false;
        if (!SameHeader(ref memory, running, loaded))
        {
            NativeForegroundDosVectors.UnLoadSeg(dos, loaded);
            PublicShellFileServices.SetError(dos, DOS.Error.InvalidResidentLibrary);
            return false;
        }
        image = loaded;
        return true;
    }

    /// <summary>Reclaims an image when CreateNewProc did not take ownership.</summary>
    public static void Abort(APTR dos, BPTR image)
    {
        if (image.IsNull) return;
        var error = PublicShellFileServices.GetError(dos);
        NativeForegroundDosVectors.UnLoadSeg(dos, image);
        PublicShellFileServices.SetError(dos, (DOS.Error)error);
    }

    private static unsafe BPTR RunningImage(ref CopperSharpNativeDosPlatform memory,
        APTR task, APTR entry)
    {
        if (!DosProcessCodec.IsMapped(ref memory, task) || entry.IsNull) return BPTR.Null;
        var array = ((Process*)task.Raw)->SegmentList.Address;
        if (array.IsNull || !memory.IsMapped(array, DosClassicProcessSegments.Size)) return BPTR.Null;
        // Shells place their segment in slot 4; a directly started Shell may
        // still have it in slot 3. Both are documented Process segment slots.
        var slots = (DosClassicProcessSegments*)array.Raw;
        var first = slots->ShellSegment;
        if (ContainsEntry(ref memory, first, entry, true)) return first;
        first = slots->ProgramSegment;
        return ContainsEntry(ref memory, first, entry, true) ? first : BPTR.Null;
    }

    internal static bool IsPermanentShell(ref CopperSharpNativeDosPlatform memory, APTR dos, APTR entry)
    {
        global::Amiga.Exec.Forbid();
        var found = ContainsPermanentImage(ref memory, dos, entry, Text("Shell")) ||
            ContainsPermanentImage(ref memory, dos, entry, Text("CopperOS-Shell-Image"));
        global::Amiga.Exec.Permit();
        return found;
    }

    private static unsafe bool ContainsPermanentImage(ref CopperSharpNativeDosPlatform memory,
        APTR dos, APTR entry, APTR name)
    {
        var resident = APTR.Null;
        while ((resident = PublicShellResidentVectors.FindSegment(dos, name, resident, 1)).IsNotNull)
        {
            var segment = (Segment*)resident.Raw;
            if (DosSegmentCodec.IsMapped(ref memory, resident) && segment->UseCount == -1 &&
                ContainsEntry(ref memory, segment->SegmentList, entry, false)) return true;
        }
        return false;
    }

    private static unsafe bool ContainsEntry(ref CopperSharpNativeDosPlatform memory,
        BPTR first, APTR entry, bool requireAllocationSize)
    {
        var segment = first;
        while (segment.IsNotNull)
        {
            var address = segment.Address.Raw;
            if (address < 4 || address > uint.MaxValue - 4 ||
                !memory.IsMapped(APTR.FromPointer(address - 4), DosHunkSegmentHeader.Size)) return false;
            var allocation = address - 4;
            var header = (DosHunkSegmentHeader*)allocation;
            var bytes = header->AllocationSize;
            if (bytes >= DosHunkSegmentHeader.Size && allocation <= uint.MaxValue - bytes)
            {
                if (entry.Raw >= address + 4 && entry.Raw < allocation + bytes) return true;
            }
            else if (requireAllocationSize) return false;
            segment = header->Next;
        }
        return false;
    }

    private static unsafe PackageHeader* ReadPackageHeader(ref CopperSharpNativeDosPlatform memory, BPTR image)
    {
        var segment = image.Address.Raw;
        var size = (uint)sizeof(PackageSegment);
        if (segment < 4) return null;
        var allocation = segment - 4;
        if (allocation > uint.MaxValue - size || !memory.IsMapped(APTR.FromPointer(allocation), size)) return null;
        var hunk = (PackageSegment*)allocation;
        if (hunk->Segment.AllocationSize < size) return null;
        var code = &hunk->Package;
        if (code->Branch != HeaderBranch || code->Magic != HeaderMagic || code->Version != HeaderVersion)
            return null;
        return code;
    }

    private static unsafe bool SameHeader(ref CopperSharpNativeDosPlatform memory, BPTR first, BPTR second)
    {
        var a = ReadPackageHeader(ref memory, first);
        if (a == null) return false;
        var b = ReadPackageHeader(ref memory, second);
        if (b == null) return false;
        var left = a->Digest;
        var right = b->Digest;
        for (var word = 0; word < DigestWords; word++)
            if (*left++ != *right++) return false;
        return true;
    }

    private static APTR Text(CString value) => APTR.FromPointer(CString.ToUInt32(value));
}

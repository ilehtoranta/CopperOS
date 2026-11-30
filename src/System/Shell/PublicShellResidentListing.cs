using Amiga;
using CopperSharp.Compiler;
using CopperSharp.Sdk.Amiga;
using CopperStart.Dos;
using System.Runtime.InteropServices;

namespace CopperOS.Shell.Dos;

/// <summary>Snapshots resident names while the DOS list is protected, then writes outside Forbid.</summary>
internal static class PublicShellResidentListing
{
    private const int OutputBytes = 1024;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private unsafe struct ListingTags
    {
        public TagItem MatchPattern;
        public TagItem From;
        public TagItem System;
        public TagItem Load;
        public TagItem End;
        public fixed byte Pattern[32];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private unsafe struct OutputBuffer
    {
        public APTR Dos;
        public BPTR Output;
        public uint Count;
        public fixed byte Bytes[OutputBytes];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private unsafe struct SnapshotEntry
    {
        public int UseCount;
        public byte NameLength;
        // The name continues up to NameLength bytes.
        public fixed byte Name[1];
    }

    private struct BufferedWriter : IShellResidentListWriter
    {
        // Native generic values use a single four-byte guest pointer.
        public APTR Context;

        public unsafe int WriteByte(BPTR handle, byte value)
        {
            var buffer = (OutputBuffer*)Context.Raw;
            if (handle != buffer->Output || (buffer->Count == OutputBytes && !Drain())) return -1;
            var count = buffer->Count;
            APTR.WriteUInt8(APTR.FromPointer((uint)buffer->Bytes), (int)count, value);
            buffer->Count = count + 1;
            return value;
        }
        public unsafe bool Drain()
        {
            var buffer = (OutputBuffer*)Context.Raw;
            var count = buffer->Count;
            if (count == 0) return true;
            if (PublicShellFileServices.Write(buffer->Dos, buffer->Output,
                APTR.FromPointer((uint)buffer->Bytes), count) != (int)count) return false;
            buffer->Count = 0;
            return true;
        }
        public bool TryGetInternalCommandEnabled(APTR cli, uint commandIdentity, out uint enabled)
        {
            var shell = new DosShellNativePlatform(APTR.Null);
            return shell.TryGetInternalCommandEnabled(cli, commandIdentity, out enabled);
        }
        public bool IsMapped(APTR address, uint size)
        { var memory = new CopperSharpNativeDosPlatform(); return memory.IsMapped(address, size); }
        public byte ReadUInt8(APTR address, int offset = 0) => APTR.ReadUInt8(address, offset);
        public ushort ReadUInt16(APTR address, int offset = 0) => APTR.ReadUInt16(address, offset);
        public uint ReadUInt32(APTR address, int offset = 0) => APTR.ReadUInt32(address, offset);
        public void WriteUInt8(APTR address, int offset, byte value) => APTR.WriteUInt8(address, offset, value);
        public void WriteUInt16(APTR address, int offset, ushort value) => APTR.WriteUInt16(address, offset, value);
        public void WriteUInt32(APTR address, int offset, uint value) => APTR.WriteUInt32(address, offset, value);
        public void Clear(APTR address, uint size) { for (var i = 0u; i < size; i++) WriteUInt8(address, (int)i, 0); }
        public void Copy(APTR source, APTR destination, uint size)
        { for (var i = 0u; i < size; i++) WriteUInt8(destination, (int)i, ReadUInt8(source, (int)i)); }
    }

    public static unsafe bool List(ref DosShellNativePlatform shell, APTR cli, BPTR output, uint includeSystem)
    {
        if (cli.IsNull || output.IsNull || includeSystem > 1) return false;
        var dos = global::Amiga.Exec.OpenLibraryRaw("dos.library", 37);
        if (dos.IsNull) return false;
        var memory = new CopperSharpNativeDosPlatform();
        var modern = PublicShellResidentServices.SupportsTagVector(dos, -DosLvo.FindSegmentTagList);
        ListingTags tags = default;
        var error = DOS.Error.None;
        if (modern)
        {
            var pattern = APTR.FromPointer((uint)tags.Pattern);
            var expression = APTR.FromPointer(CString.ToUInt32("#?"));
            if (ResidentListingDosVectors.ParsePatternNoCase(dos, expression, pattern, 32) < 0)
                error = (DOS.Error)PublicShellFileServices.GetError(dos);
            tags.MatchPattern = TagItem.Create((uint)DosFindSegmentTag.MatchPattern, pattern.Raw);
            tags.From.Tag = (uint)DosFindSegmentTag.From;
            tags.System.Tag = (uint)DosFindSegmentTag.System;
            tags.Load.Tag = (uint)DosFindSegmentTag.Load;
        }
        var snapshot = APTR.Null;
        var capacity = 2048u;
        var used = 0u;
        while (error == DOS.Error.None)
        {
            snapshot = APTR.FromPointer(global::Amiga.Exec.AllocMem(capacity,
                global::Amiga.Exec.MemoryFlags.Public));
            if (snapshot.IsNull) { error = DOS.Error.NoFreeStore; break; }
            used = 0;
            global::Amiga.Exec.Forbid();
            var found = modern ? TryFindTaggedHead(ref memory, dos, ref tags, out var head) :
                TryFindV40Head(ref memory, dos, out head);
            var status = found ? CaptureEntries(ref memory, head, snapshot, capacity, ref used) : 2;
            var capturedError = PublicShellFileServices.GetError(dos);
            global::Amiga.Exec.Permit();
            if (status == 0) break;
            global::Amiga.Exec.FreeMem(snapshot.Raw, capacity);
            snapshot = APTR.Null;
            if (status != 1)
            { error = capturedError == 0 ? DOS.Error.ObjectWrongType : (DOS.Error)capturedError; break; }
            if (capacity > uint.MaxValue / 2) { error = DOS.Error.NoFreeStore; break; }
            capacity *= 2;
        }
        var success = false;
        if (error == DOS.Error.None)
        {
            var buffer = (OutputBuffer*)global::Amiga.Exec.AllocMem((uint)sizeof(OutputBuffer),
                global::Amiga.Exec.MemoryFlags.Public).Raw;
            if (buffer == null) error = DOS.Error.NoFreeStore;
            else
            {
                // Reconcile any earlier buffered output before the bulk DOS
                // writes, preserving order on a caller-owned output handle.
                buffer->Dos = dos;
                buffer->Output = output;
                buffer->Count = 0;
                var writer = new BufferedWriter { Context = APTR.FromPointer((uint)buffer) };
                success = ShellPacketDosVectors.Flush(dos, output) != 0 &&
                    ShellResidentListFormatter.WriteHeader(ref writer, output) &&
                    WriteEntries(ref shell, ref writer, cli, output, snapshot, used, includeSystem) &&
                    writer.Drain();
                var writeError = PublicShellFileServices.GetError(dos);
                global::Amiga.Exec.FreeMem((uint)buffer, (uint)sizeof(OutputBuffer));
                PublicShellFileServices.SetError(dos, (DOS.Error)writeError);
            }
            if (!success && error == DOS.Error.None) error = (DOS.Error)PublicShellFileServices.GetError(dos);
        }
        if (snapshot.IsNotNull) global::Amiga.Exec.FreeMem(snapshot.Raw, capacity);
        if (!success && error == DOS.Error.None) error = DOS.Error.ObjectWrongType;
        PublicShellFileServices.SetError(dos, error);
        global::Amiga.Exec.CloseLibrary(dos);
        return success;
    }

    // V40 has no public way to enumerate unknown names. Its SDK RootNode and
    // DosInfo layouts expose the resident-list head at di_NetHand. Isolate
    // that compatibility fallback here; V50 uses FindSegmentTagList instead.
    private static unsafe bool TryFindV40Head(ref CopperSharpNativeDosPlatform memory, APTR dos,
        out APTR head)
    {
        head = APTR.Null;
        var root = ((DosLibrary*)dos.Raw)->Root;
        if (root.IsNull || !memory.IsMapped(root, DosLayout.RootNode.Info + 4)) return false;
        var info = ((RootNode*)root.Raw)->Info.Address;
        if (info.IsNull || !memory.IsMapped(info, DosLayout.DosInfo.NetworkHandler + 4)) return false;
        head = BPTR.FromRaw(((DosInfo*)info.Raw)->NetworkHandler.Raw).Address;
        return true;
    }

    private static bool TryFindTaggedHead(ref CopperSharpNativeDosPlatform memory, APTR dos,
        ref ListingTags tags, out APTR head)
    {
        // The tag API enumerates ordinary and system entries separately.
        // Find the first of each, then follow the public Segment links so
        // entries of the two kinds keep their actual list order.
        head = APTR.Null;
        tags.From.Data = 0;
        tags.System.Data = 0;
        var tagList = TagItem.AddressOf(ref tags.MatchPattern);
        var ordinary = PublicShellResidentVectors.FindSegmentTagList(dos, tagList);
        var error = PublicShellFileServices.GetError(dos);
        if (ordinary.IsNull && error != 0 && error != (int)DOS.Error.ObjectNotFound) return false;
        tags.System.Data = 1;
        var system = PublicShellResidentVectors.FindSegmentTagList(dos, tagList);
        error = PublicShellFileServices.GetError(dos);
        if (system.IsNull && error != 0 && error != (int)DOS.Error.ObjectNotFound) return false;
        head = ordinary.IsNotNull ? ordinary : system;
        if (ordinary.IsNotNull && system.IsNotNull && ordinary != system)
        {
            if (!Follows(ref memory, ordinary, system, out var systemFollows)) return false;
            if (!systemFollows)
            {
                if (!Follows(ref memory, system, ordinary, out var ordinaryFollows) || !ordinaryFollows) return false;
                head = system;
            }
        }
        return true;
    }

    private static unsafe bool Follows(ref CopperSharpNativeDosPlatform memory, APTR first,
        APTR target, out bool found)
    {
        found = false;
        var current = first;
        while (current.IsNotNull)
        {
            if (current == target) { found = true; return true; }
            if (!DosSegmentCodec.IsMapped(ref memory, current)) return false;
            current = ((Segment*)current.Raw)->Next.Address;
        }
        return true;
    }

    private static unsafe int CaptureEntries(ref CopperSharpNativeDosPlatform memory, APTR head,
        APTR snapshot, uint capacity, ref uint used)
    {
        var current = head;
        while (current.IsNotNull)
        {
            if (!DosSegmentCodec.IsMapped(ref memory, current)) return 2;
            var segment = (Segment*)current.Raw;
            var name = DosSegmentCodec.NameAddress(current);
            var length = (uint)APTR.ReadUInt8(name, 0);
            if (!memory.IsMapped(name, length + 1)) return 2;
            var size = EntryBytes(length);
            if (used > capacity || size > capacity - used) return 1;
            var entry = (SnapshotEntry*)(snapshot.Raw + used);
            entry->UseCount = segment->UseCount;
            global::Amiga.Exec.CopyMem(name, APTR.FromPointer((uint)&entry->NameLength), length + 1);
            used += size;
            current = segment->Next.Address;
        }
        return 0;
    }

    private static uint EntryBytes(uint length) => (length + 8) & ~3u;

    private static unsafe bool WriteEntries(ref DosShellNativePlatform shell, ref BufferedWriter writer,
        APTR cli, BPTR output, APTR snapshot, uint used, uint includeSystem)
    {
        var offset = 0u;
        var wroteInternals = false;
        while (offset < used)
        {
            var entry = (SnapshotEntry*)(snapshot.Raw + offset);
            var count = entry->UseCount;
            var length = (uint)entry->NameLength;
            var name = APTR.FromPointer((uint)entry->Name);
            var ownInternal = count == -2 &&
                (ShellInternalCommandResolver.Resolve(ref shell, name, length) != ShellInternalCommand.Unknown ||
                 ShellTextParser.EqualsPacked(ref shell, name, length, 0x2e6b6574, 0) ||
                 ShellTextParser.EqualsPacked(ref shell, name, length, 0x2e627261, 0) ||
                 ShellTextParser.EqualsPacked(ref shell, name, length, 0x2e6b6579, 0));
            // The shared Shell keeps its built-ins in Shell-owned state. Place
            // them where DOS's built-in entries occur, or before the system
            // Shell module when this DOS has no such entries of its own.
            var shellModule = count == -1 && length == 5 &&
                ShellTextParser.EqualsPacked(ref shell, name, length, 0x5368656c, 0x6c000000);
            if (!wroteInternals && (ownInternal || shellModule))
            {
                if (!ShellResidentListFormatter.WriteInternals(ref writer, cli, output)) return false;
                wroteInternals = true;
            }
            var selected = !ownInternal && (count >= 0 || count == -2 || (includeSystem != 0 && count == -1));
            if (selected && !ShellResidentListFormatter.WriteEntry(ref writer, output, name, length, count))
                return false;
            offset += EntryBytes(length);
        }
        return offset == used && (wroteInternals || ShellResidentListFormatter.WriteInternals(ref writer, cli, output));
    }
}

[AmigaLibrary("dos.library::shell-resident-list", AmigaLibraryBasePolicy.CallerProvided)]
internal static class ResidentListingDosVectors
{
    [AmigaLvo(DosLvo.ParsePatternNoCase)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern int ParsePatternNoCase([M68kRegister(M68kRegister.A6)] APTR dos,
        [M68kRegister(M68kRegister.D1)] APTR source, [M68kRegister(M68kRegister.D2)] APTR target,
        [M68kRegister(M68kRegister.D3)] int size);
}

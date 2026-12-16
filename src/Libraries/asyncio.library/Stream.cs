using Amiga;
using CopperSharp.Compiler;
using CopperSharp.Sdk.Amiga;
using F = Amiga.AsyncIOLayout.AsyncFile;

namespace CopperOS.AsyncIO;

public static partial class AsyncLibrary
{
    // Private data follows the published 154-byte prefix. Each stream has at
    // most one outstanding packet. Its second buffer belongs to the caller.
    private const int BufferedReply = 154, Reply = 156, PendingBytes = 160, Error = 164, HookMessage = 168;
    private const int Scratch = 176, Allocation = 180, Quad = 184, Header = 200;

    private static int Fail(uint dos, DOS.Error error)
    {
        Files.SetIoErr(dos, (uint)error);
        return -1;
    }

    private static uint Create(uint dos, uint name, uint handle, uint mode, int size)
    {
        if (mode > 2 || size < 0 || size > 0x7fff0000) { Fail(dos, DOS.Error.BadNumber); return 0; }
        if (name == 0 && handle == 0) { Fail(dos, DOS.Error.InvalidLock); return 0; }
        var half = size == 0 ? 4096u : (((uint)size + 1023) >> 10) << 9;
        var bytes = Header + 2 * half;
        var file = Exec.AllocMem(bytes, Exec.MemoryFlags.Public | Exec.MemoryFlags.Clear).Raw;
        if (file == 0) { Fail(dos, DOS.Error.NoFreeStore); return 0; }
        if (name != 0)
            handle = Files.Open(dos, name, mode == 0 ? (uint)DOS.FileMode.OldFile :
                mode == 1 ? (uint)DOS.FileMode.NewFile : (uint)DOS.FileMode.ReadWrite);
        if (handle == 0 || mode == 2 && Files.Seek(dos, handle, 0, 1) == -1)
        {
            var error = Files.IoErr(dos);
            if (name != 0 && handle != 0) Files.Close(dos, handle);
            Exec.FreeMem(file, bytes); Files.SetIoErr(dos, error); return 0;
        }
        W(file, Allocation, bytes); W(file, F.File, handle); W(file, F.BlockSize, 512);
        W(file, F.Buffer0, file + Header); W(file, F.Buffer1, file + Header + half);
        W(file, F.BufferSize, half); W(file, F.Offset, file + Header);
        Set(file, F.CloseFileHandle, (byte)(name == 0 ? 0 : 1));
        Set(file, F.ReadMode, (byte)(mode == 0 ? 1 : 0));
        var handler = R(handle << 2, DosLayout.FileHandle.Type);
        // Borrowed handles must also advance the DOS owner’s buffered cursor.
        if (handler != 0 && name != 0)
        {
            var port = Exec.CreateMsgPort();
            if (port.IsNotNull) { W(file, Reply, port.Raw); W(file, F.Handler, handler); }
        }
        if (mode == 0) Submit(dos, file, file+Header, half);
        else W(file, F.BytesLeft, half);
        return file;
    }

    private static void Submit(uint dos, uint file, uint buffer, uint size)
    {
        var handle = R(file, F.File); var read = B(file, F.ReadMode) != 0;
        var message = file + F.Packet;
        var packet = message + DosLayout.StandardPacket.Packet;
        W(file, PendingBytes, size);
        Set(file, F.PacketPending, 1);
        if (R(file, F.Handler) == 0)
        {
            // NIL: and non-packet handles still have DOS read/write semantics.
            var result = read ? Files.Read(dos, handle, buffer, (int)size) : Files.Write(dos, handle, buffer, (int)size);
            W(packet, DosLayout.DosPacket.Result1, (uint)result);
            W(packet, DosLayout.DosPacket.Result2, result < 0 ? Files.IoErr(dos) : 0);
            return;
        }
        W(message, 10, packet);
        APTR.WriteUInt16(APTR.FromPointer(message), 18, (ushort)StandardPacket.Size);
        W(packet, DosLayout.DosPacket.Link, message);
        W(packet, DosLayout.DosPacket.Type, read ? 82u : 87u);
        W(packet, DosLayout.DosPacket.Argument1, R(handle << 2, DosLayout.FileHandle.Argument1));
        W(packet, DosLayout.DosPacket.Argument2, buffer);
        W(packet, DosLayout.DosPacket.Argument3, size);
        Files.SendPkt(dos, packet, R(file, F.Handler), R(file, Reply));
    }

    private static int Drain(uint dos, uint file)
    {
        // Peek may have collected the second buffer without consuming it.
        // Its port message is gone, so return the cached count exactly once.
        if (B(file, BufferedReply) != 0)
        {
            Set(file, BufferedReply, 0);
            return (int)R(file, F.LastResult1);
        }
        if (B(file, F.PacketPending) == 0) return R(file, Error) == 0 ? 0 : Fail(dos, (DOS.Error)R(file, Error));
        var port = APTR.FromPointer(R(file, Reply));
        if (port.IsNotNull)
        {
            Exec.WaitPort(port);
            Exec.GetMsg(port);
        }
        Set(file, F.PacketPending, 0);
        var packet = file + F.Packet + DosLayout.StandardPacket.Packet;
        var result = (int)R(packet, DosLayout.DosPacket.Result1);
        W(file, F.LastResult1, (uint)result);
        if (result < 0 || result > R(file, PendingBytes) || B(file, F.ReadMode) == 0 && result != R(file, PendingBytes))
        {
            var error = R(packet, DosLayout.DosPacket.Result2);
            if (error == 0) error = (uint)(B(file, F.ReadMode) == 0 ? DOS.Error.DiskFull : DOS.Error.InvalidLock);
            W(file, Error, error);
            return Fail(dos, (DOS.Error)error);
        }
        return result;
    }

    private static uint Buffer(uint file, uint index) => R(file, index == 0 ? F.Buffer0 : F.Buffer1);

    private static int Refill(uint dos, uint file)
    {
        var index = R(file, F.CurrentBuffer);
        var size = Drain(dos, file);
        if (size <= 0) { if (size == 0) Files.SetIoErr(dos, 0); return size; }
        W(file, F.Offset, Buffer(file, index)); W(file, F.BytesLeft, (uint)size);
        index ^= 1; W(file, F.CurrentBuffer, index);
        Submit(dos, file, Buffer(file, index), R(file, F.BufferSize));
        return size;
    }

    private static int ReadData(uint dos, uint file, uint data, int length, uint hook)
    {
        if (file == 0 || B(file, F.ReadMode) == 0) return Fail(dos, DOS.Error.InvalidLock);
        if (length < 0 || length != 0 && data == 0 && hook == 0) return Fail(dos, DOS.Error.BadNumber);
        var done = 0u;
        while (done < (uint)length)
        {
            var left = R(file, F.BytesLeft);
            if (left == 0)
            {
                if (Refill(dos, file) < 0) return -1;
                left = R(file, F.BytesLeft);
            }
            var part = (uint)length - done;
            if (part > left) part = left;
            var source = R(file, F.Offset);
            if (hook != 0)
            {
                W(file, HookMessage, source); W(file, HookMessage+4, part);
                if (Callbacks.Read(APTR.FromPointer(R(hook, 8)), hook, file, file+HookMessage) == 0) return -1;
            }
            else if (part != 0) Exec.CopyMem(APTR.FromPointer(source), APTR.FromPointer(data+done), part);
            if (part == 0) break;
            W(file, F.Offset, source + part); W(file, F.BytesLeft, left-part);
            done += part;
        }
        return (int)done;
    }

    private static int Flush(uint dos, uint file)
    {
        if (Drain(dos, file) < 0) return -1;
        var used = R(file, F.BufferSize) - R(file, F.BytesLeft);
        if (used == 0) return 0;
        var buffer = Buffer(file, R(file, F.CurrentBuffer));
        Submit(dos, file, buffer, used);
        W(file, F.BytesLeft, R(file, F.BufferSize)); W(file, F.Offset, buffer);
        return Drain(dos, file);
    }

    private static int WriteData(uint dos, uint file, uint data, int length)
    {
        if (file == 0 || B(file, F.ReadMode) != 0) return Fail(dos, DOS.Error.InvalidLock);
        if (length < 0 || length != 0 && data == 0) return Fail(dos, DOS.Error.BadNumber);
        if (R(file, Error) != 0) return Fail(dos, (DOS.Error)R(file, Error));
        var done = 0u;
        while (done < (uint)length)
        {
            var part = (uint)length - done; var left = R(file, F.BytesLeft);
            if (part > left) part = left;
            var target = R(file, F.Offset);
            Exec.CopyMem(APTR.FromPointer(data+done), APTR.FromPointer(target), part);
            done += part;
            if (part == left)
            {
                if (Drain(dos, file) < 0) return -1;
                var index = R(file, F.CurrentBuffer);
                Submit(dos, file, Buffer(file, index), R(file, F.BufferSize));
                index ^= 1; W(file, F.CurrentBuffer, index);
                W(file, F.Offset, Buffer(file, index)); W(file, F.BytesLeft, R(file, F.BufferSize));
            }
            else { W(file, F.Offset, target+part); W(file, F.BytesLeft, left-part); }
        }
        return length;
    }

    private static int SeekPhysical(uint dos, uint file, int position, int mode)
    {
        var handle = R(file, F.File);
        if (R(file, F.Handler) == 0) return Files.Seek(dos, handle, position, mode);
        // Packet reads and writes advance the handler cursor independently
        // of DOS buffering. Use the same handler for all positioning.
        var message = file + F.Packet;
        var packet = message + DosLayout.StandardPacket.Packet;
        W(message, 10, packet);
        APTR.WriteUInt16(APTR.FromPointer(message), 18, (ushort)StandardPacket.Size);
        W(packet, DosLayout.DosPacket.Link, message);
        W(packet, DosLayout.DosPacket.Type, (uint)DosPacketAction.Seek);
        W(packet, DosLayout.DosPacket.Argument1, R(handle << 2, DosLayout.FileHandle.Argument1));
        W(packet, DosLayout.DosPacket.Argument2, (uint)position);
        W(packet, DosLayout.DosPacket.Argument3, (uint)mode);
        var port = APTR.FromPointer(R(file, Reply));
        Files.SendPkt(dos, packet, R(file, F.Handler), port.Raw);
        Exec.WaitPort(port); Exec.GetMsg(port);
        var result = (int)R(packet, DosLayout.DosPacket.Result1);
        Files.SetIoErr(dos, result == -1 ? R(packet, DosLayout.DosPacket.Result2) : 0);
        return result;
    }

    private static long WidePhysical(uint dos, uint file, int high, int low, int mode)
    {
        if (R(file, F.Handler) == 0)
        {
            // Keep the owner's DOS cache and cursor synchronized. Older DOS
            // bases lack the extended vectors and can only accept LONGs.
            if (APTR.ReadUInt16(APTR.FromPointer(dos), 16) >= 1066)
                return Files.Seek64(dos, R(file, F.File), high, low, mode);
            return high == low >> 31 ? SeekPhysical(dos, file, low, mode) : Fail(dos, DOS.Error.SeekError);
        }
        // ACTION_SEEK64 uses pointers to two big-endian quads. Handlers
        // predating the extension may still accept a classic seek.
        var message = file + F.Packet;
        var packet = message + DosLayout.StandardPacket.Packet;
        W(file, Quad, (uint)high); W(file, Quad+4, (uint)low);
        W(message, 10, packet);
        APTR.WriteUInt16(APTR.FromPointer(message), 18, (ushort)StandardPacket.Size);
        W(packet, DosLayout.DosPacket.Link, message);
        W(packet, DosLayout.DosPacket.Type, 26400);
        W(packet, DosLayout.DosPacket.Argument1, R(R(file, F.File) << 2, DosLayout.FileHandle.Argument1));
        W(packet, DosLayout.DosPacket.Argument2, file + Quad);
        W(packet, DosLayout.DosPacket.Argument3, (uint)mode);
        W(packet, DosLayout.DosPacket.Argument4, file + Quad + 8);
        var port = APTR.FromPointer(R(file, Reply));
        Files.SendPkt(dos, packet, R(file, F.Handler), port.Raw);
        Exec.WaitPort(port); Exec.GetMsg(port);
        if (R(packet, DosLayout.DosPacket.Result1) != 0)
        {
            Files.SetIoErr(dos, 0);
            return ((long)R(file, Quad+8) << 32) | R(file, Quad+12);
        }
        var error = R(packet, DosLayout.DosPacket.Result2);
        if (error == (uint)DOS.Error.ActionNotKnown && high == low >> 31)
            return SeekPhysical(dos, file, low, mode);
        return Fail(dos, (DOS.Error)error);
    }

    // Undo both consumed packet read-ahead and unused bytes before seeking.
    private static int Reconcile(uint dos, uint file)
    {
        var extra = Drain(dos, file);
        if (extra < 0) return -1;
        var unread = (int)R(file, F.BytesLeft) + extra;
        if (unread != 0 && SeekPhysical(dos, file, -unread, 0) == -1)
        {
            // A non-seekable handler still owns the same physical position.
            // Keep both buffers readable after the failed rewind.
            if (extra > 0) Set(file, BufferedReply, 1);
            return -1;
        }
        W(file, F.BytesLeft, 0);
        return 0;
    }

    private static int Seek(uint dos, uint file, int position, int mode)
    {
        if (file == 0) return Fail(dos, DOS.Error.InvalidLock);
        if (mode < -1 || mode > 1) return Fail(dos, DOS.Error.SeekError);
        var read = B(file, F.ReadMode) != 0;
        if ((read ? Reconcile(dos, file) : Flush(dos, file)) < 0) return -1;
        var previous = SeekPhysical(dos, file, position, mode);
        if (read)
        {
            var error = previous == -1 ? Files.IoErr(dos) : 0;
            Submit(dos, file, Buffer(file, R(file, F.CurrentBuffer)), R(file, F.BufferSize));
            if (previous == -1) Files.SetIoErr(dos, error);
        }
        return previous;
    }

    private static int CloseFile(uint dos, uint file)
    {
        if (file == 0) return Fail(dos, DOS.Error.InvalidLock);
        var owned = B(file, F.CloseFileHandle) != 0;
        var result = B(file, F.ReadMode) == 0 ? Flush(dos, file) : owned ? Drain(dos, file) : Reconcile(dos, file);
        var error = result < 0 ? Files.IoErr(dos) : 0;
        if (owned && Files.Close(dos, R(file, F.File)) == 0 && error == 0)
        {
            error = Files.IoErr(dos);
            if (error == 0) error = (uint)DOS.Error.InvalidLock;
        }
        if (R(file, Reply) != 0) Exec.DeleteMsgPort(APTR.FromPointer(R(file, Reply)));
        Exec.FreeMem(file, R(file, Allocation));
        return error == 0 ? 0 : Fail(dos, (DOS.Error)error);
    }
}

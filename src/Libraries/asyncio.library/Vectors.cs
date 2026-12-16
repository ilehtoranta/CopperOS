using Amiga;
using CopperSharp.Compiler;
using CopperSharp.Sdk.Amiga;
using F = Amiga.AsyncIOLayout.AsyncFile;

namespace CopperOS.AsyncIO;

public static partial class AsyncLibrary
{
    private static int ReadByte(uint dos, uint file)
    {
        if (file == 0 || B(file, F.ReadMode) == 0) return Fail(dos, DOS.Error.InvalidLock);
        if (R(file, F.BytesLeft) == 0 && Refill(dos, file) <= 0) return -1;
        var source = R(file, F.Offset);
        W(file, F.Offset, source+1); W(file, F.BytesLeft, R(file, F.BytesLeft)-1);
        return B(source, 0);
    }

    private static int Line(uint dos, uint file, uint data, int length, bool discardTail)
    {
        if (data == 0 || length < 2) return Fail(dos, DOS.Error.BadNumber);
        if (file == 0 || B(file, F.ReadMode) == 0)
        { Set(data, 0, 0); return Fail(dos, DOS.Error.InvalidLock); }
        var used = 0;
        // Walk each resident buffer once. Publish the cursor only at a
        // buffer boundary or when returning the line to the caller.
        while (discardTail || used < length-1)
        {
            var left = (int)R(file, F.BytesLeft);
            if (left == 0)
            {
                left = Refill(dos, file);
                if (left < 0) { Set(data, used, 0); return -1; }
                if (left == 0) break;
            }
            var source = R(file, F.Offset);
            var room = length-1-used;
            var limit = !discardTail && left > room ? room : left;
            var count = 0;
            var newline = false;
            while (count < limit)
            {
                if (B(source, count++) == 10) { newline = true; break; }
            }
            var copy = count > room ? room : count;
            if (copy > 0) Exec.CopyMem(APTR.FromPointer(source), APTR.FromPointer(data+(uint)used), (uint)copy);
            used += copy;
            W(file, F.Offset, source+(uint)count);
            W(file, F.BytesLeft, (uint)(left-count));
            if (newline)
            {
                if (count > room) Set(data, used-1, 10);
                break;
            }
        }
        Set(data, used, 0);
        return used;
    }

    [M68kExport("copperos.asyncio.OpenAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static uint OpenAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint name,
        [M68kRegister(M68kRegister.D0)] uint mode,
        [M68kRegister(M68kRegister.D1)] int size)
        => Create(R(lib, Dos), name, 0, mode, size);

    [M68kExport("copperos.asyncio.OpenAsyncFromFH")] [return: M68kRegister(M68kRegister.D0)]
    public static uint OpenAsyncFromFH([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint handle,
        [M68kRegister(M68kRegister.D0)] uint mode,
        [M68kRegister(M68kRegister.D1)] int size)
        => Create(R(lib, Dos), 0, handle, mode, size);

    [M68kExport("copperos.asyncio.CloseAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static int CloseAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file)
        => CloseFile(R(lib, Dos), file);

    [M68kExport("copperos.asyncio.SeekAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static int SeekAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.D0)] int position,
        [M68kRegister(M68kRegister.D1)] int mode)
        => Seek(R(lib, Dos), file, position, mode);

    [M68kExport("copperos.asyncio.ReadAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static int ReadAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.A1)] uint data,
        [M68kRegister(M68kRegister.D0)] int length)
        => ReadData(R(lib, Dos), file, data, length, 0);

    [M68kExport("copperos.asyncio.WriteAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static int WriteAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.A1)] uint data,
        [M68kRegister(M68kRegister.D0)] int length)
        => WriteData(R(lib, Dos), file, data, length);

    [M68kExport("copperos.asyncio.ReadCharAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static int ReadCharAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file)
        => ReadByte(R(lib, Dos), file);

    [M68kExport("copperos.asyncio.WriteCharAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static int WriteCharAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.D0)] uint value)
    {
        if (file == 0) return Fail(R(lib, Dos), DOS.Error.InvalidLock);
        Set(file, Scratch, (byte)value);
        return WriteData(R(lib, Dos), file, file+Scratch, 1);
    }

    [M68kExport("copperos.asyncio.ReadLineAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static int ReadLineAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.A1)] uint data,
        [M68kRegister(M68kRegister.D0)] int length)
        => Line(R(lib, Dos), file, data, length, true);

    [M68kExport("copperos.asyncio.WriteLineAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static int WriteLineAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.A1)] uint data)
    {
        if (data == 0) return Fail(R(lib, Dos), DOS.Error.BadNumber);
        var length = 0;
        while (B(data, length) != 0) length++;
        return WriteData(R(lib, Dos), file, data, length);
    }

    [M68kExport("copperos.asyncio.FGetsAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static uint FGetsAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.A1)] uint data,
        [M68kRegister(M68kRegister.D0)] int length)
        => Line(R(lib, Dos), file, data, length, false) > 0 ? data : 0;

    [M68kExport("copperos.asyncio.FGetsLenAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static uint FGetsLenAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.A1)] uint data,
        [M68kRegister(M68kRegister.D0)] int length,
        [M68kRegister(M68kRegister.A2)] uint count)
    {
        var actual = Line(R(lib, Dos), file, data, length, false);
        if (count != 0) W(count, 0, (uint)actual);
        return actual > 0 ? data : 0;
    }

    [M68kExport("copperos.asyncio.PeekAsync")] [return: M68kRegister(M68kRegister.D0)]
    public static int PeekAsync([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.A1)] uint data,
        [M68kRegister(M68kRegister.D0)] int length)
    {
        var dos = R(lib, Dos);
        // A peek spanning the two resident buffers need not seek. Collect
        // read-ahead once, preserving the result for the next refill.
        if (file != 0 && data != 0 && length > 0 && B(file, F.ReadMode) != 0)
        {
            if (R(file, F.BytesLeft) == 0)
            {
                var ready = Refill(dos, file);
                if (ready <= 0) return ready;
            }
            var left = R(file, F.BytesLeft);
            if ((uint)length <= left)
            {
                Exec.CopyMem(APTR.FromPointer(R(file, F.Offset)), APTR.FromPointer(data), (uint)length);
                return length;
            }
            var extra = Drain(dos, file);
            if (extra < 0) return -1;
            if (extra > 0) Set(file, BufferedReply, 1);
            if (extra == 0 || (uint)length <= left + (uint)extra)
            {
                Exec.CopyMem(APTR.FromPointer(R(file, F.Offset)), APTR.FromPointer(data), left);
                if (extra == 0) { Files.SetIoErr(dos, 0); return (int)left; }
                var next = Buffer(file, R(file, F.CurrentBuffer));
                Exec.CopyMem(APTR.FromPointer(next), APTR.FromPointer(data+left), (uint)length-left);
                return length;
            }
        }
        var actual = ReadData(dos, file, data, length, 0);
        if (actual > 0 && Seek(dos, file, -actual, 0) < 0) return -1;
        return actual;
    }

    [M68kExport("copperos.asyncio.ReadAsyncPkt")] [return: M68kRegister(M68kRegister.D0)]
    public static int ReadAsyncPkt([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.A1)] uint hook,
        [M68kRegister(M68kRegister.D0)] int length)
        => ReadData(R(lib, Dos), file, 0, length, hook);

    [M68kExport("copperos.asyncio.SeekAsync64")] [return: M68kRegister(M68kRegister.D0)]
    public static long SeekAsync64([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.A0)] uint file,
        [M68kRegister(M68kRegister.D0)] int high,
        [M68kRegister(M68kRegister.D1)] int position,
        [M68kRegister(M68kRegister.D2)] int mode)
    {
        var dos = R(lib, Dos);
        if (file == 0) return Fail(dos, DOS.Error.InvalidLock);
        if (mode < -1 || mode > 1) return Fail(dos, DOS.Error.SeekError);
        var read = B(file, F.ReadMode) != 0;
        if (read)
        {
            var extra = Drain(dos, file);
            if (extra < 0) return -1;
            var unread = (int)R(file, F.BytesLeft) + extra;
            if (unread != 0 && WidePhysical(dos, file, -1, -unread, 0) == -1)
            {
                if (extra > 0) Set(file, BufferedReply, 1);
                return -1;
            }
            W(file, F.BytesLeft, 0);
        }
        else if (Flush(dos, file) < 0) return -1;
        var previous = WidePhysical(dos, file, high, position, mode);
        if (read)
        {
            var error = previous == -1 ? Files.IoErr(dos) : 0;
            Submit(dos, file, Buffer(file, R(file, F.CurrentBuffer)), R(file, F.BufferSize));
            if (previous == -1) Files.SetIoErr(dos, error);
        }
        return previous;
    }
}

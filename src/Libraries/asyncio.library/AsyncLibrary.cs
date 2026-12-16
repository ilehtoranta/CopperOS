using Amiga;
using CopperSharp.Compiler;
using CopperSharp.Sdk.Amiga;

namespace CopperOS.AsyncIO;

public static partial class AsyncLibrary
{
    public const string Id = "asyncio.library 51.2 (CopperOS m68k)";
    public const uint DataSize = 46, NegativeBytes = 204;
    private const int Segment = 38, Dos = 42;
    public static int Entry() => -1;
    private static uint R(uint a, int o) => APTR.ReadUInt32(APTR.FromPointer(a), o);
    private static void W(uint a, int o, uint value) => APTR.WriteUInt32(APTR.FromPointer(a), o, value);
    private static byte B(uint a, int o) => APTR.ReadUInt8(APTR.FromPointer(a), o);
    private static void Set(uint a, int o, byte value) => APTR.WriteUInt8(APTR.FromPointer(a), o, value);
    private static ushort Count(uint lib) => APTR.ReadUInt16(APTR.FromPointer(lib), 32);

    [M68kExport("copperos.asyncio.Init")] [return: M68kRegister(M68kRegister.D0)]
    public static uint Init([M68kRegister(M68kRegister.D0)] uint lib, [M68kRegister(M68kRegister.A0)] uint segment,
        [M68kRegister(M68kRegister.A6)] uint exec)
    {
        var dos = Exec.OpenLibraryRaw("dos.library", 37);
        if (dos.IsNull) { Exec.FreeMem(APTR.FromPointer(lib - NegativeBytes), DataSize + NegativeBytes); return 0; }
        W(lib, Segment, segment); W(lib, Dos, dos.Raw);
        Set(lib, 8, 9); W(lib, 10, CString.ToUInt32("asyncio.library"));
        Set(lib, 14, 6); W(lib, 20, 51u << 16 | 2);
        W(lib, 24, CString.ToUInt32(Id));
        return lib;
    }

    [M68kExport("copperos.asyncio.Open")] [return: M68kRegister(M68kRegister.D0)]
    public static uint Open([M68kRegister(M68kRegister.A6)] uint lib)
    {
        Exec.Forbid();
        APTR.WriteUInt16(APTR.FromPointer(lib), 32, (ushort)(Count(lib)+1));
        Set(lib, 14, (byte)(B(lib, 14) & ~8));
        Exec.Permit();
        return lib;
    }

    [M68kExport("copperos.asyncio.Close")] [return: M68kRegister(M68kRegister.D0)]
    public static uint Close([M68kRegister(M68kRegister.A6)] uint lib)
    {
        Exec.Forbid();
        var count = Count(lib)-1;
        APTR.WriteUInt16(APTR.FromPointer(lib), 32, (ushort)count);
        var remove = count == 0 && (B(lib, 14) & 8) != 0;
        Exec.Permit();
        return remove ? Expunge(lib) : 0;
    }

    [M68kExport("copperos.asyncio.Expunge")] [return: M68kRegister(M68kRegister.D0)]
    public static uint Expunge([M68kRegister(M68kRegister.A6)] uint lib)
    {
        Exec.Forbid();
        if (Count(lib) != 0) { Set(lib, 14, (byte)(B(lib, 14) | 8)); Exec.Permit(); return 0; }
        var segment = R(lib, Segment);
        Exec.Remove(APTR.FromPointer(lib));
        Exec.Permit();
        Exec.CloseLibrary(APTR.FromPointer(R(lib, Dos)));
        Exec.FreeMem(APTR.FromPointer(lib - NegativeBytes), DataSize + NegativeBytes);
        return segment;
    }

    [M68kExport("copperos.asyncio.Reserved")] [return: M68kRegister(M68kRegister.D0)]
    public static uint Reserved() => 0;
}

[AmigaLibrary("dos.library", AmigaLibraryBasePolicy.CallerProvided)]
internal static class Files
{
    [AmigaLvo(DosLvo.Open)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern uint Open([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.D1)] uint name,
        [M68kRegister(M68kRegister.D2)] uint mode);
    [AmigaLvo(DosLvo.Close)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern int Close([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.D1)] uint handle);
    [AmigaLvo(DosLvo.Seek)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern int Seek([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.D1)] uint handle,
        [M68kRegister(M68kRegister.D2)] int offset,
        [M68kRegister(M68kRegister.D3)] int mode);
    [AmigaLvo(DosLvo.Seek64)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern long Seek64([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.D1)] uint handle,
        [M68kRegister(M68kRegister.D2)] int high,
        [M68kRegister(M68kRegister.D3)] int low,
        [M68kRegister(M68kRegister.D4)] int mode);
    [AmigaLvo(DosLvo.IoErr)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern uint IoErr([M68kRegister(M68kRegister.A6)] uint lib);
    [AmigaLvo(DosLvo.SetIoErr)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern uint SetIoErr([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.D1)] uint error);
    [AmigaLvo(DosLvo.SendPkt)]
    internal static extern void SendPkt([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.D1)] uint packet,
        [M68kRegister(M68kRegister.D2)] uint handler,
        [M68kRegister(M68kRegister.D3)] uint port);
    [AmigaLvo(DosLvo.Read)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern int Read([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.D1)] uint handle,
        [M68kRegister(M68kRegister.D2)] uint buffer,
        [M68kRegister(M68kRegister.D3)] int bytes);
    [AmigaLvo(DosLvo.Write)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern int Write([M68kRegister(M68kRegister.A6)] uint lib,
        [M68kRegister(M68kRegister.D1)] uint handle,
        [M68kRegister(M68kRegister.D2)] uint buffer,
        [M68kRegister(M68kRegister.D3)] int bytes);
}

internal static class Callbacks
{
    [AmigaIndirectCall(M68kRegister.A3)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern uint Read([M68kRegister(M68kRegister.A3)] APTR entry,
        [M68kRegister(M68kRegister.A0)] uint hook, [M68kRegister(M68kRegister.A2)] uint file,
        [M68kRegister(M68kRegister.A1)] uint message);
}

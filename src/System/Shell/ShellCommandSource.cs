using Amiga;
#if COPPEROS_NATIVE_SHELL
using System.Runtime.InteropServices;
#endif

namespace CopperOS.Shell;

/// <summary>Shell-owned input for one command supplied as process arguments.</summary>
public static class ShellCommandSource
{
    private const uint Magic = 0x53434d44; // SCMD
    private const uint HeaderSize = 8;
    private const uint MaximumText = 65_535;

#if COPPEROS_NATIVE_SHELL
    [StructLayout(LayoutKind.Sequential, Pack = 2, Size = (int)HeaderSize)]
    private struct CommandHeader
    {
        public uint Magic;
        public uint Length;
    }
#endif

    /// <summary>Copies the command and appends the line terminator owned by the Shell.</summary>
    public static unsafe BPTR Create<TMemory>(ref TMemory memory, APTR text, uint length)
        where TMemory : struct, IShellRunnerMemory
    {
        if (text.IsNull || length == 0 || length > MaximumText ||
            text.Raw > uint.MaxValue - length || !memory.IsMapped(text, length)) return BPTR.Null;
        var size = HeaderSize + length + 1;
        var source = memory.AllocateRunnerMemory(size);
        if (source.IsNull || (source.Raw & 3) != 0 || source.Raw > uint.MaxValue - size ||
            !memory.IsMapped(source, size))
        {
            if (source.IsNotNull) memory.FreeRunnerMemory(source, size);
            return BPTR.Null;
        }
#if COPPEROS_NATIVE_SHELL
        var header = (CommandHeader*)source.Raw;
        var bytes = (byte*)(source.Raw + HeaderSize);
        global::Amiga.Exec.CopyMem(text, APTR.FromPointer((uint)bytes), length);
        bytes[length] = (byte)'\n';
        header->Length = length + 1;
        header->Magic = Magic;
#else
        memory.WriteUInt32(source, 0, Magic);
        memory.WriteUInt32(source, 4, length + 1);
        for (var i = 0u; i < length; i++)
            memory.WriteUInt8(source, (int)(HeaderSize + i), memory.ReadUInt8(text, (int)i));
        memory.WriteUInt8(source, (int)(HeaderSize + length), (byte)'\n');
#endif
        return BPTR.FromAddress(source);
    }

    public static bool IsValid<TMemory>(ref TMemory memory, BPTR source)
        where TMemory : struct, IAmigaGuestMemory => TryGetLength(ref memory, source, out _);

    private static unsafe bool TryGetLength<TMemory>(ref TMemory memory, BPTR source, out uint length)
        where TMemory : struct, IAmigaGuestMemory
    {
        length = 0;
        if (source.IsNull || source.Raw > (uint.MaxValue >> 2)) return false;
        var address = source.Address;
        if (address.Raw > uint.MaxValue - HeaderSize || !memory.IsMapped(address, HeaderSize)) return false;
#if COPPEROS_NATIVE_SHELL
        var header = (CommandHeader*)address.Raw;
        if (header->Magic != Magic) return false;
        length = header->Length;
#else
        if (memory.ReadUInt32(address, 0) != Magic) return false;
        length = memory.ReadUInt32(address, 4);
#endif
        return length != 0 && length <= MaximumText + 1 &&
            address.Raw <= uint.MaxValue - HeaderSize - length &&
            memory.IsMapped(address, HeaderSize + length);
    }

    /// <summary>Reads with FGets-style line and cursor behavior.</summary>
    public static unsafe bool TryRead<TMemory>(ref TMemory memory, BPTR source, uint offset,
        APTR destination, uint capacity, out uint length, out uint nextOffset, out uint eof)
        where TMemory : struct, IAmigaGuestMemory
    {
        length = 0; nextOffset = offset; eof = 0;
        if (!TryGetLength(ref memory, source, out var available) || destination.IsNull || capacity < 2 ||
            destination.Raw > uint.MaxValue - capacity || !memory.IsMapped(destination, capacity)) return false;
        if (offset >= available) { eof = 1; return true; }
        var owner = source.Address;
#if COPPEROS_NATIVE_SHELL
        var input = (byte*)(owner.Raw + HeaderSize);
        var output = (byte*)destination.Raw;
#endif
        var terminated = false;
        while (nextOffset < available && length + 1 < capacity)
        {
#if COPPEROS_NATIVE_SHELL
            var value = input[nextOffset++];
            if (value == (byte)'\n') { terminated = true; break; }
            output[length++] = value;
#else
            var value = memory.ReadUInt8(owner, (int)(HeaderSize + nextOffset++));
            if (value == (byte)'\n') { terminated = true; break; }
            memory.WriteUInt8(destination, (int)length++, value);
#endif
        }
#if COPPEROS_NATIVE_SHELL
        if (terminated && length != 0 && output[length - 1] == (byte)'\r') length--;
        output[length] = 0;
#else
        if (terminated && length != 0 && memory.ReadUInt8(destination, (int)length - 1) == (byte)'\r') length--;
        memory.WriteUInt8(destination, (int)length, 0);
#endif
        return true;
    }

    public static unsafe bool Release<TMemory>(ref TMemory memory, BPTR source)
        where TMemory : struct, IShellRunnerMemory
    {
        if (!TryGetLength(ref memory, source, out var length)) return false;
        var address = source.Address;
#if COPPEROS_NATIVE_SHELL
        ((CommandHeader*)address.Raw)->Magic = 0;
#else
        memory.WriteUInt32(address, 0, 0);
#endif
        memory.FreeRunnerMemory(address, HeaderSize + length);
        return true;
    }
}

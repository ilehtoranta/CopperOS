using Amiga;
#if COPPEROS_NATIVE_SHELL
using TemplateText = Amiga.CString;
#else
using TemplateText = System.String;
#endif

namespace CopperOS.Shell;

/// <summary>
/// Fixed ReadArgs templates used by commands that have no caller-owned
/// template storage.  The template is written into the supplied guest buffer
/// and the result array follows its terminating NUL at a four-byte-aligned
/// guest address. Native builds copy immutable C string literals directly into guest memory.
/// </summary>
internal enum ReadArgsCommandTemplate : byte
{
    Empty,
    Stack,
    Failat,
    Fault,
    Quit,
    Name,
    Cls,
    Unsetenv,
    UnsetenvOptional,
    UnsetOptional,
    Set,
    SetOptional,
    Setenv,
    SetenvOptional,
    Alias,
    Ask,
    Prompt,
    Lab,
    Dir,
    Unalias,
    Skip,
    Path,
    If,
    Run,
    Resident,
    NewShell,
    Echo,
}

// ReadArgs stores one ULONG result per template item.  Keep sequential ABI
// traversal in this bounded cursor so command code works with named records
// rather than positional byte offsets.
#if !COPPEROS_NATIVE_SHELL
[System.Runtime.InteropServices.StructLayout(
    System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 2)]
internal struct ShellReadArgsResultCursor
{
    internal APTR Base;
    internal uint ByteLength;
    internal uint Position;
}
#endif

internal static class ShellReadArgsResultCursorCodec
{
#if COPPEROS_NATIVE_SHELL
    // Each fixed result record describes the template's ULONG slots in DOS order.
    internal static bool IsMappedRecord<TPlatform>(ref TPlatform platform, APTR address, uint size)
        where TPlatform : struct, IShellPlatform =>
        address.IsNotNull && address.Raw <= uint.MaxValue - size && platform.IsMapped(address, size);
#else
    internal static bool TryCreate<TPlatform>(ref TPlatform platform,
        APTR address, uint byteLength, out ShellReadArgsResultCursor cursor)
        where TPlatform : struct, IShellPlatform
    {
        cursor = default;
        if (address.IsNull || byteLength == 0 ||
            address.Raw > uint.MaxValue - byteLength ||
            !platform.IsMapped(address, byteLength)) return false;
        cursor.Base = address;
        cursor.ByteLength = byteLength;
        return true;
    }

    internal static bool TryReadUInt32<TPlatform>(ref TPlatform platform,
        ref ShellReadArgsResultCursor cursor, out uint value)
        where TPlatform : struct, IShellPlatform
    {
        value = 0;
        if (cursor.Position > cursor.ByteLength ||
            cursor.ByteLength - cursor.Position < sizeof(uint) ||
            cursor.Position > int.MaxValue) return false;
        value = platform.ReadUInt32(cursor.Base, (int)cursor.Position);
        cursor.Position += sizeof(uint);
        return true;
    }

    internal static bool TryReadPointer<TPlatform>(ref TPlatform platform,
        ref ShellReadArgsResultCursor cursor, out APTR value)
        where TPlatform : struct, IShellPlatform
    {
        value = APTR.Null;
        if (!TryReadUInt32(ref platform, ref cursor, out var raw))
            return false;
        value = APTR.FromPointer(raw);
        return true;
    }

    internal static bool IsComplete(ShellReadArgsResultCursor cursor) =>
        cursor.Position == cursor.ByteLength;
#endif
}

internal static class ReadArgsPointerVector
{
    // DOS returns /M results as a NULL-terminated vector of guest pointers.
    internal static unsafe bool TryRead<TPlatform>(ref TPlatform platform,
        APTR list, uint index, out APTR value)
        where TPlatform : struct, IShellPlatform
    {
        value = APTR.Null;
        if (list.IsNull || index >= (uint.MaxValue - list.Raw) / sizeof(uint) ||
            !platform.IsMapped(list, (index + 1) * sizeof(uint))) return false;
#if COPPEROS_NATIVE_SHELL
        value = ((APTR*)list.Raw)[index];
#else
        value = APTR.FromPointer(platform.ReadUInt32(list, unchecked((int)(index * sizeof(uint)))));
#endif
        return true;
    }
}

internal static class ReadArgsCommandSupport
{
    public static bool Prepare<TPlatform>(
        ref TPlatform platform,
        APTR buffer,
        uint capacity,
        ReadArgsCommandTemplate template,
        uint resultBytes,
        out APTR resultArray,
        out uint templateLength)
        where TPlatform : struct, IShellPlatform
    {
        var data = GetTemplate(template);
        templateLength = data.Length;
        resultArray = APTR.Null;
        var templateBytes = templateLength + 1;
        if (buffer.IsNull || resultBytes == 0 ||
            capacity < templateBytes ||
            buffer.Raw > uint.MaxValue - capacity ||
            !platform.IsMapped(buffer, capacity))
            return false;

        // Strings may start at any byte address, but DOS stores LONG result
        // slots. Align the absolute address, not just the relative offset;
        // validate the padding and full result span before writing anything.
        var resultAddress = buffer.Raw + templateBytes;
        var padding = (4u - (resultAddress & 3u)) & 3u;
        var remaining = capacity - templateBytes;
        if (padding > remaining || resultBytes > remaining - padding)
            return false;

        Write(ref platform, buffer, data);
        resultArray = APTR.FromPointer(resultAddress + padding);
        return true;
    }

    public static bool TryWriteTemplate<TPlatform>(
        ref TPlatform platform,
        APTR buffer,
        uint capacity,
        ReadArgsCommandTemplate template,
        out uint templateLength)
        where TPlatform : struct, IShellPlatform
    {
        var data = GetTemplate(template);
        templateLength = data.Length;
        var templateBytes = templateLength + 1;
        if (buffer.IsNull || capacity < templateBytes ||
            buffer.Raw > uint.MaxValue - capacity ||
            !platform.IsMapped(buffer, capacity))
            return false;
        Write(ref platform, buffer, data);
        return true;
    }

    private readonly struct TemplateData(TemplateText text, uint length)
    {
        public readonly TemplateText Text = text;
        public readonly uint Length = length;
    }

    private static TemplateData GetTemplate(ReadArgsCommandTemplate template) => template switch
    {
        ReadArgsCommandTemplate.Empty => new("", 0),
        ReadArgsCommandTemplate.Stack => new("SIZE/N", 6),
        ReadArgsCommandTemplate.Failat => new("RCLIM/N", 7),
        ReadArgsCommandTemplate.Fault => new("ERROR/N/M", 9),
        ReadArgsCommandTemplate.Quit => new("RC/N", 4),
        ReadArgsCommandTemplate.Name => new("NAME/A", 6),
        ReadArgsCommandTemplate.Cls => new("RESET/S", 7),
        ReadArgsCommandTemplate.Unsetenv => new("NAME/A,SAVE/S", 13),
        ReadArgsCommandTemplate.UnsetenvOptional => new("NAME,SAVE/S", 11),
        ReadArgsCommandTemplate.UnsetOptional => new("NAME", 4),
        ReadArgsCommandTemplate.Set => new("NAME/A,STRING/F", 15),
        ReadArgsCommandTemplate.SetOptional => new("NAME,STRING/F", 13),
        ReadArgsCommandTemplate.Setenv => new("NAME/A,SAVE/S,STRING/F", 22),
        ReadArgsCommandTemplate.SetenvOptional => new("NAME,SAVE/S,STRING/F", 20),
        ReadArgsCommandTemplate.Alias => new("NAME,STRING/F", 13),
        ReadArgsCommandTemplate.Ask => new("PROMPT/A/F", 10),
        ReadArgsCommandTemplate.Prompt => new("PROMPT/F", 8),
        ReadArgsCommandTemplate.Lab => new("LABEL", 5),
        ReadArgsCommandTemplate.Dir => new("DIR", 3),
        ReadArgsCommandTemplate.Unalias => new("NAME", 4),
        ReadArgsCommandTemplate.Skip => new("LABEL,BACK/S", 12),
        ReadArgsCommandTemplate.Path => new("PATH/M,ADD/S,SHOW/S,RESET/S,REMOVE/S,QUIET/S", 44),
        ReadArgsCommandTemplate.If => new("NOT/S,WARN/S,ERROR/S,FAIL/S,,EQ/K,GT/K,GE/K,VAL/S,EXISTS/K,NOREQ/S", 66),
        ReadArgsCommandTemplate.Run => new("DETACH/S,QUIET/S,STACK/K/N,PRI/K/N,COMMAND/F", 44),
        ReadArgsCommandTemplate.Resident => new("NAME,FILE,ALIAS/K,REMOVE/S,ADD/S,REPLACE/S,PURE=FORCE/S,SYSTEM/S,DEFER/S", 72),
        ReadArgsCommandTemplate.NewShell => new("WINDOW,FROM", 11),
        ReadArgsCommandTemplate.Echo => new("MESSAGE/M,NOLINE/S,FIRST/K/N,LEN/K/N,TO/K", 41),
        _ => default,
    };

    private static void Write<TPlatform>(ref TPlatform platform, APTR buffer, TemplateData template)
        where TPlatform : struct, IShellPlatform
    {
#if COPPEROS_NATIVE_SHELL
        var address = APTR.FromPointer(CString.ToUInt32(template.Text));
        if (address.IsNotNull)
            platform.Copy(address, buffer, template.Length + 1);
#else
        var text = template.Text;
        if (text is null) return;
        for (var index = 0; index < text.Length; index++)
            platform.WriteUInt8(buffer, index, (byte)text[index]);
        platform.WriteUInt8(buffer, text.Length, 0);
#endif
    }

    public static int CStringLength<TPlatform>(
        ref TPlatform platform,
        APTR value,
        uint maximum)
        where TPlatform : struct, IShellPlatform
    {
        if (value.IsNull) return -1;
        for (var index = 0u; index < maximum; index++)
        {
            if (value.Raw > uint.MaxValue - index ||
                !platform.IsMapped(value, index + 1))
                return -1;
            if (platform.ReadUInt8(value, (int)index) == 0)
                return (int)index;
        }
        return -1;
    }

    public static bool CopyCString<TPlatform>(
        ref TPlatform platform,
        APTR source,
        APTR destination,
        uint destinationCapacity,
        out uint length)
        where TPlatform : struct, IShellPlatform
    {
        length = 0;
        var measured = CStringLength(ref platform, source, 65536);
        if (measured < 0 || (uint)measured > destinationCapacity ||
            (measured != 0 && (destination.IsNull ||
             !platform.IsMapped(destination, (uint)measured))))
            return false;
        for (var index = 0; index < measured; index++)
            platform.WriteUInt8(destination, index,
                platform.ReadUInt8(source, index));
        if (destination.IsNotNull && destinationCapacity > (uint)measured)
            platform.WriteUInt8(destination, measured, 0);
        length = (uint)measured;
        return true;
    }
}

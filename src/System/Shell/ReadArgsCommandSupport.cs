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
/// by the host adapter. Native builds borrow the immutable template and keep
/// the same four-byte-aligned result slot layout in the command workspace.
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
    public static bool TryRead<TPlatform>(
        ref TPlatform platform,
        in CommandInvocation invocation,
        APTR buffer,
        uint capacity,
        ReadArgsCommandTemplate template,
        uint resultBytes,
        out APTR resultArray,
        out APTR rdArgs)
        where TPlatform : struct, IShellPlatform
    {
        rdArgs = APTR.Null;
        return Prepare(ref platform, buffer, capacity, template, resultBytes,
            out resultArray, out var templateAddress, out var templateLength) &&
            platform.TryReadArgs(invocation.ArgumentText, invocation.ArgumentLength,
                templateAddress, templateLength, resultArray, resultBytes, out rdArgs) &&
            rdArgs.IsNotNull;
    }

    public static bool Prepare<TPlatform>(
        ref TPlatform platform,
        APTR buffer,
        uint capacity,
        ReadArgsCommandTemplate template,
        uint resultBytes,
        out APTR resultArray,
        out APTR templateAddress,
        out uint templateLength)
        where TPlatform : struct, IShellPlatform
    {
        var text = GetTemplate(template);
        templateLength = GetLength(text);
        resultArray = APTR.Null;
        templateAddress = APTR.Null;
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

        templateAddress = ResolveTemplate(ref platform, buffer, text, templateLength);
        resultArray = APTR.FromPointer(resultAddress + padding);
        return true;
    }

    public static bool TryPrepareTemplate<TPlatform>(
        ref TPlatform platform,
        APTR buffer,
        uint capacity,
        ReadArgsCommandTemplate template,
        out APTR templateAddress,
        out uint templateLength)
        where TPlatform : struct, IShellPlatform
    {
        var text = GetTemplate(template);
        templateLength = GetLength(text);
        templateAddress = APTR.Null;
        var templateBytes = templateLength + 1;
        if (buffer.IsNull || capacity < templateBytes ||
            buffer.Raw > uint.MaxValue - capacity ||
            !platform.IsMapped(buffer, capacity))
            return false;
        templateAddress = ResolveTemplate(ref platform, buffer, text, templateLength);
        return true;
    }

    // A length word precedes each NUL-terminated template and keeps its text word aligned.
    private static TemplateText GetTemplate(ReadArgsCommandTemplate template) => template switch
    {
        ReadArgsCommandTemplate.Empty => (TemplateText)"\0\u0000",
        ReadArgsCommandTemplate.Stack => (TemplateText)"\0\u0006SIZE/N",
        ReadArgsCommandTemplate.Failat => (TemplateText)"\0\u0007RCLIM/N",
        ReadArgsCommandTemplate.Fault => (TemplateText)"\0\u0009ERROR/N/M",
        ReadArgsCommandTemplate.Quit => (TemplateText)"\0\u0004RC/N",
        ReadArgsCommandTemplate.Name => (TemplateText)"\0\u0006NAME/A",
        ReadArgsCommandTemplate.Cls => (TemplateText)"\0\u0007RESET/S",
        ReadArgsCommandTemplate.Unsetenv => (TemplateText)"\0\u000dNAME/A,SAVE/S",
        ReadArgsCommandTemplate.UnsetenvOptional => (TemplateText)"\0\u000bNAME,SAVE/S",
        ReadArgsCommandTemplate.UnsetOptional => (TemplateText)"\0\u0004NAME",
        ReadArgsCommandTemplate.Set => (TemplateText)"\0\u000fNAME/A,STRING/F",
        ReadArgsCommandTemplate.SetOptional => (TemplateText)"\0\u000dNAME,STRING/F",
        ReadArgsCommandTemplate.Setenv => (TemplateText)"\0\u0016NAME/A,SAVE/S,STRING/F",
        ReadArgsCommandTemplate.SetenvOptional => (TemplateText)"\0\u0014NAME,SAVE/S,STRING/F",
        ReadArgsCommandTemplate.Alias => (TemplateText)"\0\u000dNAME,STRING/F",
        ReadArgsCommandTemplate.Ask => (TemplateText)"\0\u000aPROMPT/A/F",
        ReadArgsCommandTemplate.Prompt => (TemplateText)"\0\u0008PROMPT/F",
        ReadArgsCommandTemplate.Lab => (TemplateText)"\0\u0005LABEL",
        ReadArgsCommandTemplate.Dir => (TemplateText)"\0\u0003DIR",
        ReadArgsCommandTemplate.Unalias => (TemplateText)"\0\u0004NAME",
        ReadArgsCommandTemplate.Skip => (TemplateText)"\0\u000cLABEL,BACK/S",
        ReadArgsCommandTemplate.Path => (TemplateText)"\0\u002cPATH/M,ADD/S,SHOW/S,RESET/S,REMOVE/S,QUIET/S",
        ReadArgsCommandTemplate.If => (TemplateText)"\0\u0042NOT/S,WARN/S,ERROR/S,FAIL/S,,EQ/K,GT/K,GE/K,VAL/S,EXISTS/K,NOREQ/S",
        ReadArgsCommandTemplate.Run => (TemplateText)"\0\u002cDETACH/S,QUIET/S,STACK/K/N,PRI/K/N,COMMAND/F",
        ReadArgsCommandTemplate.Resident => (TemplateText)"\0\u0048NAME,FILE,ALIAS/K,REMOVE/S,ADD/S,REPLACE/S,PURE=FORCE/S,SYSTEM/S,DEFER/S",
        ReadArgsCommandTemplate.NewShell => (TemplateText)"\0\u000bWINDOW,FROM",
        ReadArgsCommandTemplate.Echo => (TemplateText)"\0\u0029MESSAGE/M,NOLINE/S,FIRST/K/N,LEN/K/N,TO/K",
        _ => default!,
    };

    private static unsafe uint GetLength(TemplateText text)
    {
#if COPPEROS_NATIVE_SHELL
        var counted = (ushort*)CString.ToUInt32(text);
        return counted == null ? 0u : *counted;
#else
        return text is null ? 0u : text[1];
#endif
    }

    private static APTR ResolveTemplate<TPlatform>(
        ref TPlatform platform, APTR buffer, TemplateText text, uint length)
        where TPlatform : struct, IShellPlatform
    {
#if COPPEROS_NATIVE_SHELL
        var address = CString.ToUInt32(text);
        if (address != 0)
            return APTR.FromPointer(address + sizeof(ushort));
#else
        if (text is not null)
        {
            for (var index = 0; index < (int)length; index++)
                platform.WriteUInt8(buffer, index, (byte)text[index + sizeof(ushort)]);
            platform.WriteUInt8(buffer, (int)length, 0);
        }
#endif
        return buffer;
    }

#if !COPPEROS_NATIVE_SHELL
    private static int CStringLength<TPlatform>(
        ref TPlatform platform,
        CONST_STRPTR value,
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
#endif

    public static unsafe bool CopyCString<TPlatform>(
        ref TPlatform platform,
        APTR source,
        APTR destination,
        uint destinationCapacity,
        out uint length)
        where TPlatform : struct, IShellPlatform
    {
        length = 0;
#if COPPEROS_NATIVE_SHELL
        var measured = ShellCString.Measure(source, 65536);
#else
        var measured = CStringLength(ref platform, source, 65536);
#endif
        if (measured < 0 || (uint)measured > destinationCapacity ||
            (measured != 0 && (destination.IsNull ||
             !platform.IsMapped(destination, (uint)measured))))
            return false;
#if COPPEROS_NATIVE_SHELL
        // The DOS platform copies bytes forward, including for overlapping buffers.
        if (measured != 0) platform.Copy(source, destination, (uint)measured);
        if (destination.IsNotNull && destinationCapacity > (uint)measured)
            ((byte*)destination.Raw)[measured] = 0;
#else
        for (var index = 0; index < measured; index++)
            platform.WriteUInt8(destination, index,
                platform.ReadUInt8(source, index));
        if (destination.IsNotNull && destinationCapacity > (uint)measured)
            platform.WriteUInt8(destination, measured, 0);
#endif
        length = (uint)measured;
        return true;
    }
}

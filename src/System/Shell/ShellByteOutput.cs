using Amiga;
#if COPPEROS_NATIVE_SHELL
using OutputLiteral = Amiga.CString;
#else
using OutputLiteral = System.String;
#endif

namespace CopperOS.Shell;

internal static class ShellByteOutput
{
    // Keep the buffered DOS writes and stop at the first failed byte.
    internal static unsafe bool WriteLiteral<TPlatform>(ref TPlatform platform, BPTR output, OutputLiteral text)
        where TPlatform : struct, IShellResidentListWriter
    {
#if COPPEROS_NATIVE_SHELL
        var bytes = (byte*)CString.ToUInt32(text);
        while (*bytes != 0)
            if (platform.WriteByte(output, *bytes++) < 0) return false;
#else
        for (var index = 0; index < text.Length; index++)
            if (platform.WriteByte(output, (byte)text[index]) < 0) return false;
#endif
        return true;
    }

    internal static unsafe bool WriteUnsigned<TPlatform>(ref TPlatform platform, BPTR output, uint value)
        where TPlatform : struct, IShellResidentListWriter
    {
        byte* text = stackalloc byte[ShellDecimalText.StorageBytes];
        var end = text + ShellDecimalText.WriteUnsigned(text, value);
        while (text != end)
            if (platform.WriteByte(output, *text++) < 0) return false;
        return true;
    }
}

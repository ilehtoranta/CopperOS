using Amiga;

namespace CopperOS.Shell;

/// <summary>Shell-owned diagnostic bytes, written before command streams close.</summary>
public static class ShellScriptDiagnostics
{
    public static bool WriteSyntaxError<TPlatform>(ref TPlatform platform, BPTR output)
        where TPlatform : struct, IShellPlatform =>
        !output.IsNull && platform.TryFlushShellOutput(output) &&
        ShellByteOutput.WriteLiteral(ref platform, output, "Syntax error\n") &&
        platform.TryFlushShellOutput(output);

    public static bool WriteMissingCommand<TPlatform>(ref TPlatform platform, BPTR output,
        APTR name, uint length) where TPlatform : struct, IShellPlatform =>
        !output.IsNull && platform.TryFlushShellOutput(output) && platform.Write(output, name, length) == (int)length &&
        ShellByteOutput.WriteLiteral(ref platform, output, ": Unknown command\n") &&
        platform.TryFlushShellOutput(output);

    public static bool WriteReturnCode<TPlatform>(ref TPlatform platform, BPTR output,
        APTR name, uint length, int result) where TPlatform : struct, IShellPlatform
    {
        if (output.IsNull || !platform.TryFlushShellOutput(output) || platform.Write(output, name, length) != (int)length ||
            !ShellByteOutput.WriteLiteral(ref platform, output, " failed returncode ")) return false;
        var magnitude = unchecked((uint)result);
        if (result < 0)
        {
            if (platform.WriteByte(output, (byte)'-') < 0) return false;
            magnitude = unchecked(0u - magnitude);
        }
        return ShellByteOutput.WriteUnsigned(ref platform, output, magnitude) &&
            platform.WriteByte(output, (byte)'\n') >= 0 && platform.TryFlushShellOutput(output);
    }

    public static bool WriteDosError<TPlatform>(ref TPlatform platform, BPTR output,
        int error, APTR scratch, uint capacity) where TPlatform : struct, IShellPlatform
    {
        if (output.IsNull || !platform.TryFormatShellError(error, scratch, capacity, out var length))
            return false;
        // V40 internal commands print the DOS catalogue text without a header.
        // CopperStart's catalogue can start with an uppercase ASCII letter.
        var first = platform.ReadUInt8(scratch, 0);
        if (first >= (byte)'A' && first <= (byte)'Z')
            platform.WriteUInt8(scratch, 0, (byte)(first + 32));
        return platform.TryFlushShellOutput(output) && platform.Write(output, scratch, length) == (int)length &&
            platform.WriteByte(output, (byte)'\n') >= 0 && platform.TryFlushShellOutput(output);
    }
}

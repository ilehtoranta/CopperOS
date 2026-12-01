using Amiga;
using CopperSharp.Compiler;
using CopperSharp.Sdk.Amiga;

namespace CopperOS.Shell;

/// <summary>Shell diagnostics using the public DOS fault catalogue.</summary>
internal static class PublicShellFaultServices
{
    private const uint BufferSize = 384;

    public static unsafe bool WriteFaults<TMemory>(ref TMemory memory, APTR dos, BPTR output,
        APTR codes, uint count) where TMemory : struct, IShellRunnerMemory
    {
        if (output.IsNull) return Fail(dos, DOS.Error.InvalidLock);
        if (codes.IsNull || (codes.Raw & 1) != 0 || count == 0 || count > FaultCommand.MaximumErrorCodes ||
            codes.Raw > uint.MaxValue - count * 4 || !memory.IsMapped(codes, count * 4))
            return Fail(dos, DOS.Error.ObjectWrongType);
        var buffer = AllocateBuffer(ref memory);
        if (buffer.IsNull) return Fail(dos, DOS.Error.NoFreeStore);
        var text = (byte*)buffer.Raw;
        var values = (ReadArgsLongValueRecord*)codes.Raw;
        var success = true;
        for (var index = 0u; index < count && success; index++)
        {
            var code = values[index].Value;
            var length = CopyPrefix("Fault ", text);
            length += WriteNumber(text + length, code);
            text[length++] = (byte)':';
            text[length++] = (byte)' ';
            length = AppendFault(dos, code, text, length);
            success = PublicShellFileServices.Write(dos, output, buffer, length) == (int)length;
        }
        return FinishOutput(ref memory, dos, buffer, success, 0);
    }

    public static unsafe bool WriteWhy<TMemory>(ref TMemory memory, APTR dos, BPTR output,
        APTR cli) where TMemory : struct, IShellRunnerMemory
    {
        if (output.IsNull) return Fail(dos, DOS.Error.InvalidLock);
        if (cli.IsNull || !DosCommandLineInterfaceCodec.IsMapped(ref memory, cli))
            return Fail(dos, DOS.Error.ObjectWrongType);
        var code = ((CommandLineInterface*)cli.Raw)->Result2;
        var buffer = AllocateBuffer(ref memory);
        if (buffer.IsNull) return Fail(dos, DOS.Error.NoFreeStore);
        var text = (byte*)buffer.Raw;
        uint length;
        if (code == 0) length = CopyPrefix("The last command did not set a return code\n", text);
        else length = AppendFault(dos, code, text, CopyPrefix("Last command failed because : ", text));
        var success = PublicShellFileServices.Write(dos, output, buffer, length) == (int)length;
        return FinishOutput(ref memory, dos, buffer, success, code);
    }

    private static APTR AllocateBuffer<TMemory>(ref TMemory memory) where TMemory : struct, IShellRunnerMemory
    {
        var buffer = memory.AllocateRunnerMemory(BufferSize);
        if (buffer.IsNull) return APTR.Null;
        if (buffer.Raw <= uint.MaxValue - BufferSize && memory.IsMapped(buffer, BufferSize)) return buffer;
        memory.FreeRunnerMemory(buffer, BufferSize);
        return APTR.Null;
    }

    private static unsafe uint CopyPrefix(CString prefix, byte* text)
    {
        var source = (byte*)CString.ToUInt32(prefix);
        var cursor = text;
        byte value;
        while ((value = *source++) != 0) *cursor++ = value;
        return (uint)cursor - (uint)text;
    }

    private static unsafe uint WriteNumber(byte* text, int code)
    {
        const int MaximumDigits = 10;
        var output = text;
        var number = unchecked((uint)code);
        if (code < 0)
        {
            *output++ = (byte)'-';
            number = unchecked(0u - number);
        }
        var end = output + MaximumDigits;
        var digit = end;
        // Generate the decimal suffix backwards, then move it to the prefix.
        do
        {
            var quotient = number / 10u;
            *--digit = (byte)('0' + (number - quotient * 10u));
            number = quotient;
        } while (number != 0);
        while (digit != end) *output++ = *digit++;
        return (uint)output - (uint)text;
    }

    private static unsafe uint AppendFault(APTR dos, int code, byte* text, uint length)
    {
        var message = text + length;
        *message = 0;
        _ = PublicShellFaultVectors.Fault(dos, code, APTR.Null, APTR.FromPointer((uint)message),
            (int)(BufferSize - length));
        var first = *message;
        if (first >= (byte)'A' && first <= (byte)'Z') *message = (byte)(first + 32);
        var limit = text + BufferSize - 1;
        while (message < limit && *message != 0) message++;
        *message++ = (byte)'\n';
        return (uint)message - (uint)text;
    }

    private static bool FinishOutput<TMemory>(ref TMemory memory, APTR dos, APTR buffer, bool success,
        int successError) where TMemory : struct, IShellRunnerMemory
    {
        var error = success ? successError : PublicShellFileServices.GetError(dos);
        if (!success && error == 0) error = (int)DOS.Error.ObjectWrongType;
        memory.FreeRunnerMemory(buffer, BufferSize);
        PublicShellFileServices.SetError(dos, (DOS.Error)error);
        return success;
    }

    private static bool Fail(APTR dos, DOS.Error error)
    {
        PublicShellFileServices.SetError(dos, error);
        return false;
    }
}

[AmigaLibrary("dos.library::shell-fault", AmigaLibraryBasePolicy.CallerProvided)]
internal static class PublicShellFaultVectors
{
    [AmigaLvo(DosLvo.Fault)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern int Fault([M68kRegister(M68kRegister.A6)] APTR dos,
        [M68kRegister(M68kRegister.D1)] int code, [M68kRegister(M68kRegister.D2)] APTR header,
        [M68kRegister(M68kRegister.D3)] APTR buffer, [M68kRegister(M68kRegister.D4)] int size);
}

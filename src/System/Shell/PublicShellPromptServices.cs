using Amiga;
using CopperSharp.Compiler;
using CopperSharp.Sdk.Amiga;
using CopperStart.Dos;

namespace CopperOS.Shell;

/// <summary>Reads public CLI BSTRs and renders Shell prompt substitutions.</summary>
internal static class PublicShellPromptServices
{
    private struct Context
    {
        public ShellScriptTextSlice Prompt, Directory;
        public int ShellNumber, ReturnCode;
    }

    public static unsafe bool Set<TMemory>(ref TMemory memory, APTR dos, APTR cli,
        APTR value, uint length, uint reset) where TMemory : struct, IShellRunnerMemory
    {
        if (reset > 1 || CurrentProcess(cli) == null)
            return Fail(dos, DOS.Error.ObjectWrongType);
        var actual = value;
        var copy = APTR.Null;
        if (reset != 0) actual = Text("%N.%S>");
        else
        {
            var size = length == 0 ? 1u : length;
            if (value.IsNull || length > 255 || value.Raw > uint.MaxValue - size ||
                !memory.IsMapped(value, size)) return Fail(dos, DOS.Error.ObjectWrongType);
            var bytes = (byte*)value.Raw;
            for (var i = 0u; i < length; i++)
                if (bytes[i] == 0) return Fail(dos, DOS.Error.ObjectWrongType);
            copy = memory.AllocateRunnerMemory(length + 1);
            if (copy.IsNull || copy.Raw > uint.MaxValue - length - 1 || !memory.IsMapped(copy, length + 1))
            {
                if (copy.IsNotNull) memory.FreeRunnerMemory(copy, length + 1);
                return Fail(dos, DOS.Error.NoFreeStore);
            }
            if (length != 0) global::Amiga.Exec.CopyMem(value, copy, length);
            ((byte*)copy.Raw)[length] = 0;
            actual = copy;
        }
        var result = PublicShellPromptVectors.SetPrompt(dos, actual);
        var error = PublicShellFileServices.GetError(dos);
        if (copy.IsNotNull) memory.FreeRunnerMemory(copy, length + 1);
        if (result == 0) { PublicShellFileServices.SetError(dos, (DOS.Error)error); return false; }
        PublicShellFileServices.SetError(dos, DOS.Error.None);
        return true;
    }

    public static unsafe bool CopyTemplate(APTR dos, APTR cli, APTR destination,
        uint capacity, out uint length)
    {
        length = 0;
        var memory = new CopperSharpNativeDosPlatform();
        if (destination.IsNull || capacity == 0 || capacity > int.MaxValue ||
            destination.Raw > uint.MaxValue - capacity || !memory.IsMapped(destination, capacity) ||
            !ReadContext(cli, out var context)) return Fail(dos, DOS.Error.ObjectWrongType);
        if (context.Prompt.Length >= capacity) return Fail(dos, DOS.Error.LineTooLong);
        length = context.Prompt.Length;
        if (length != 0) global::Amiga.Exec.CopyMem(context.Prompt.Data, destination, length);
        ((byte*)destination.Raw)[length] = 0;
        PublicShellFileServices.SetError(dos, DOS.Error.None);
        return true;
    }

    public static bool WritePrompt(APTR dos, APTR cli, BPTR output)
    {
        if (output.IsNull || !ReadContext(cli, out var context))
            return Fail(dos, DOS.Error.ObjectWrongType);
        return WriteSpan(dos, output, context.Prompt.Data, context.Prompt.Length, in context);
    }

    public static bool WriteLiteral(APTR dos, APTR cli, BPTR output, APTR text, uint length)
    {
        var memory = new CopperSharpNativeDosPlatform();
        if (output.IsNull || length > 255 || (length != 0 && (text.IsNull ||
            text.Raw > uint.MaxValue - length || !memory.IsMapped(text, length))) ||
            !ReadContext(cli, out var context)) return Fail(dos, DOS.Error.ObjectWrongType);
        return WriteSpan(dos, output, text, length, in context);
    }

    private static unsafe bool WriteSpan(APTR dos, BPTR output, APTR text, uint length, in Context context)
    {
        var cursor = (byte*)text.Raw;
        var end = cursor + length;
        for (var scan = cursor; scan < end; scan++)
            if (*scan == (byte)'`') return Fail(dos, DOS.Error.ActionNotKnown);
        while (cursor < end)
        {
            var ch = *cursor++;
            if (ch == (byte)'%' && cursor < end)
            {
                var kind = *cursor;
                if (kind == (byte)'N' || kind == (byte)'R')
                {
                    if (!WriteNumber(dos, output, kind == (byte)'N' ? context.ShellNumber : context.ReturnCode)) return false;
                    cursor++; continue;
                }
                if (kind == (byte)'S')
                {
                    var directory = (byte*)context.Directory.Data.Raw;
                    for (var n = 0u; n < context.Directory.Length; n++)
                        if (PublicShellFileServices.WriteByte(dos, output, directory[n]) < 0) return false;
                    cursor++; continue;
                }
            }
            if (PublicShellFileServices.WriteByte(dos, output, ch) < 0) return false;
        }
        PublicShellFileServices.SetError(dos, DOS.Error.None);
        return true;
    }

    private static unsafe bool WriteNumber(APTR dos, BPTR output, int value)
    {
        byte* text = stackalloc byte[ShellDecimalText.StorageBytes];
        var length = ShellDecimalText.Write(text, value);
        for (var i = 0u; i < length; i++)
            if (PublicShellFileServices.WriteByte(dos, output, text[i]) < 0) return false;
        return true;
    }

    private static unsafe bool ReadContext(APTR cli, out Context context)
    {
        context = default;
        var process = CurrentProcess(cli);
        if (process == null) return false;
        var record = (CommandLineInterface*)cli.Raw;
        if (!ReadBstr(record->Prompt, out var prompt) ||
            !ReadBstr(record->CurrentDirectoryName, out var directory)) return false;
        context.Prompt = prompt;
        context.Directory = directory;
        context.ShellNumber = process->TaskNumber;
        context.ReturnCode = record->ReturnCode;
        return true;
    }

    private static unsafe Process* CurrentProcess(APTR cli)
    {
        var task = global::Amiga.Exec.FindTask(CString.FromPointer(0));
        var memory = new CopperSharpNativeDosPlatform();
        if (cli.IsNull || task.IsNull || !DosProcessCodec.IsMapped(ref memory, task) ||
            !DosCommandLineInterfaceCodec.IsMapped(ref memory, cli)) return null;
        var process = (Process*)task.Raw;
        return process->CommandLineInterface.Address == cli ? process : null;
    }

    private static unsafe bool ReadBstr(BPTR pointer, out ShellScriptTextSlice slice)
    {
        slice = default;
        if (pointer.IsNull) return true;
        var text = pointer.Address;
        var memory = new CopperSharpNativeDosPlatform();
        if (text.IsNull || !memory.IsMapped(text, 1)) return false;
        var length = (uint)*(byte*)text.Raw;
        if (text.Raw > uint.MaxValue - length - 1 || !memory.IsMapped(text, length + 1)) return false;
        slice = new ShellScriptTextSlice(APTR.FromPointer(text.Raw + 1), length);
        return true;
    }

    private static bool Fail(APTR dos, DOS.Error error)
    {
        PublicShellFileServices.SetError(dos, error);
        return false;
    }

    private static APTR Text(CString value) => APTR.FromPointer(CString.ToUInt32(value));
}

[AmigaLibrary("dos.library::shell-prompt", AmigaLibraryBasePolicy.CallerProvided)]
internal static class PublicShellPromptVectors
{
    [AmigaLvo(DosLvo.SetPrompt)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern int SetPrompt([M68kRegister(M68kRegister.A6)] APTR dos,
        [M68kRegister(M68kRegister.D1)] APTR value);
}

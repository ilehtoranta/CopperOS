using Amiga;
using CopperStart.Dos;

namespace CopperOS.Shell.Dos;

public partial struct DosShellNativePlatform
{
    private bool ExecuteForeground(APTR cli, APTR frame,
        in ShellScriptCommandInvocation command, in ShellScriptLookupResult lookup,
        BPTR input, BPTR output, BPTR error, out int result, out APTR continuation)
    {
        var dos = new CopperSharpNativeDosPlatform();
        continuation = APTR.Null;
        var executed = lookup.Kind == ShellScriptLookupKind.Script
            ? DosShellNativeForegroundCore.ExecuteScript(dos, cli,
                in command, in lookup, input, output, error, out result)
            : DosShellNativeForegroundCore.Execute(dos, cli,
                in command, in lookup, input, output, error, out result);
        if (!TryGetShellError(out var savedError)) return false;
        // Loader/I/O/allocation errors are command failures. The interactive
        // Shell keeps reading after publishing their DOS error.
        if (!executed) result = (int)ShellCommandResult.Error;
        var adopted = !executed || AdoptNativeCommandInput(cli, frame);
        _ = SetShellError((DOS.Error)savedError);
        return adopted;
    }

    private unsafe bool AdoptNativeCommandInput(APTR cli, APTR frame)
    {
        var stored = FindRunnerRecord(cli, out _);
        if (stored == null || stored->Frame != frame) return false;
        var commandLine = (CommandLineInterface*)cli.Raw;
        var currentInput = commandLine->CurrentInput;
        if (currentInput.IsNull) return true;
        if (currentInput == commandLine->StandardInput)
        {
            // System's command-text reader is deliberately separate from the
            // CLI's standard input. Ordinary commands must not replace it.
            return true;
        }
        var name = (byte*)commandLine->CommandFile.Address.Raw;
        if (name == null) return true;
        var length = (uint)*name++;
        if (length == 0) return true;
        var previous = stored->ScriptTemporaryPathLength != 0
            ? stored->ScriptTemporaryPath : stored->ScriptSourcePath;
        var previousLength = stored->ScriptTemporaryPathLength != 0
            ? stored->ScriptTemporaryPathLength : stored->ScriptSourcePathLength;
        var previousName = (byte*)previous.Raw;
        var same = length == previousLength && previousName != null;
        for (var i = 0u; same && i < length; i++)
            same = previousName[i] == name[i];
        // A closed source handle may be reused for the new work file. Compare
        // the CLI handoff name as well as its BPTR before retaining ownership.
        var oldInput = stored->Input;
        if (same && currentInput == oldInput) return true;
        var releaseOldInput = stored->InputOwned == 2;
        var temporaryName = (byte*)stored->ScriptTemporaryPath.Raw;
        for (var i = 0u; i < length; i++)
            temporaryName[i] = name[i];
        temporaryName[length] = 0;
        stored->Input = currentInput;
        stored->InputOwned = 1;
        stored->ScriptTemporaryPathLength = length;
        if (releaseOldInput && !ShellCommandSource.Release(ref this, oldInput)) return false;

        var state = ShellScriptFrameCodec.GetValidatedNativeState(ref this, frame);
        if (state == null) return false;
        state->CurrentLine++;
        state->CurrentOffset = 0;
        state->Flags &= ~ShellScriptFrameFlags.Interactive;
        return true;
    }

    private unsafe void FinishNativeReader(APTR cli, APTR frame)
    {
        var dos = CreateDos();
        var state = ShellScriptFrameCodec.GetValidatedNativeState(ref this, frame);
        if (state == null) return;
        var flags = state->Flags;
        var commandLine = (CommandLineInterface*)cli.Raw;
        var currentInput = commandLine->CurrentInput;
        var standardInput = commandLine->StandardInput;
        var reader = FindRunnerRecord(cli, out _);
        var borrowedInput = reader != null && reader->InputOwned == 0 &&
            reader->Input == currentInput && currentInput != standardInput;
        // Packet startup owns this borrowed stream. Leave it visible for its
        // owner to close; Execute can instead close it and adopt a new reader.
        if (!borrowedInput)
            commandLine->CurrentInput = standardInput;
        var ended = (flags & (ShellScriptFrameFlags.EndRequested |
            ShellScriptFrameFlags.Interactive)) != 0;
        if ((flags & ShellScriptFrameFlags.EndRequested) != 0)
            _ = ShellProcessState.TryRequestEnd(ref this, cli);
        commandLine->Interactive = !ended && FileIsInteractive(standardInput) != 0 ? -1 : 0;
        _ = ShellCliState.TryClearCommandFile(ref dos, cli);
    }
}

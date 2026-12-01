using Amiga;
using CopperSharp.Compiler;
using CopperSharp.Sdk.Amiga;
using CopperStart.Dos;

namespace CopperOS.Shell.Dos;

/// <summary>Initializes and retires a DOS packet-started Shell using public vectors.</summary>
internal static class DosShellPacketStartup
{
    private const int CloseOutput = 1;
    private const int UserInput = 2;
    private const int SystemCommand = 4;
    private const int Asynchronous = 8;

    public static unsafe uint Run(APTR task)
    {
        var dos = global::Amiga.Exec.OpenLibraryRaw("dos.library", 37);
        if (dos.IsNull) return 20;
        var packet = ShellPacketDosVectors.WaitPkt(dos);
        if (packet.IsNull) { global::Amiga.Exec.CloseLibrary(dos); return 20; }
        var guest = new CopperSharpNativeDosPlatform();
        var process = (Process*)task.Raw;
        var segments = process->SegmentList.Address;
        if (segments.IsNotNull && guest.IsMapped(segments, DosClassicProcessSegments.Size))
        {
            var array = (DosClassicProcessSegments*)segments.Raw;
            if (array->ShellSegment.IsNull)
            {
                array->ShellSegment = array->ProgramSegment;
                array->ProgramSegment = BPTR.Null;
            }
        }
        var startupPacket = (DosPacket*)packet.Raw;
        if (startupPacket->Result2 != 0)
        {
            ReplyOriginal(dos, packet);
            global::Amiga.Exec.CloseLibrary(dos);
            return 20;
        }
        var newCli = startupPacket->Result1 != 0;
        var flags = newCli ? ShellPacketDosVectors.CliInitNewcli(dos, packet) :
            ShellPacketDosVectors.CliInitRun(dos, packet);
        var valid = flags < 0;
        if (!valid && unchecked((uint)PublicShellFileServices.GetError(dos)) == task.Raw)
        {
            // CliInit already returned the packet on this error path.
            global::Amiga.Exec.CloseLibrary(dos);
            return 20;
        }
        var closeStreams = !valid || (flags & Asynchronous) != 0;
        if (newCli || closeStreams)
        {
            ReplyOriginal(dos, packet);
            packet = APTR.Null;
        }
        var cli = process->CommandLineInterface.Address;
        if (!DosCommandLineInterfaceCodec.IsMapped(ref guest, cli))
        {
            if (packet.IsNotNull)
                ShellPacketDosVectors.ReplyPkt(dos, packet, 20, PublicShellFileServices.GetError(dos));
            global::Amiga.Exec.CloseLibrary(dos);
            return 20;
        }
        var commandLine = (CommandLineInterface*)cli.Raw;
        var currentInput = commandLine->CurrentInput;
        var standardOutput = commandLine->StandardOutput;
        commandLine->ReturnCode = 0;
        commandLine->Result2 = 0;
        if (currentInput.IsNotNull) NativeForegroundDosVectors.SelectInput(dos, currentInput);
        if (standardOutput.IsNotNull) NativeForegroundDosVectors.SelectOutput(dos, standardOutput);
        var system = valid && (flags & SystemCommand) != 0;
        if (system)
            commandLine->Interactive = 0;
        // Execute resumes cli_StandardInput after its command stream ends;
        // System terminates at the end of that stream.
        _ = DosShellNativeChildCore.RunFromInitializedCli(task, cli, newCli || (valid && !system));
        var result = commandLine->ReturnCode;
        var result2 = commandLine->Result2;
        var standardInput = commandLine->StandardInput;
        currentInput = commandLine->CurrentInput;
        standardOutput = commandLine->StandardOutput;
        var output = PublicShellFileServices.Output(dos);
        if (output.IsNotNull) ShellPacketDosVectors.Flush(dos, output);
        if (currentInput.IsNotNull && currentInput != standardInput && currentInput != standardOutput)
        {
            if (standardInput.IsNotNull) NativeForegroundDosVectors.SelectInput(dos, standardInput);
            _ = PublicShellFileServices.Close(dos, currentInput);
        }
        if ((closeStreams || (flags & UserInput) == 0) && standardInput.IsNotNull)
            _ = PublicShellFileServices.Close(dos, standardInput);
        if ((closeStreams || (flags & CloseOutput) != 0) && standardOutput.IsNotNull &&
            standardOutput != standardInput)
            _ = PublicShellFileServices.Close(dos, standardOutput);
        if (packet.IsNotNull) ShellPacketDosVectors.ReplyPkt(dos, packet, result, result2);
        var directory = PublicShellPathVectors.CurrentDir(dos, BPTR.Null);
        if (directory.IsNotNull) PublicShellPathVectors.UnLock(dos, directory);
        global::Amiga.Exec.CloseLibrary(dos);
        return unchecked((uint)result);
    }

    private static unsafe void ReplyOriginal(APTR dos, APTR packet)
    {
        var original = (DosPacket*)packet.Raw;
        ShellPacketDosVectors.ReplyPkt(dos, packet, original->Result1, original->Result2);
    }
}

[AmigaLibrary("dos.library::shell-startup", AmigaLibraryBasePolicy.CallerProvided)]
internal static class ShellPacketDosVectors
{
    [AmigaLvo(DosLvo.WaitPkt)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern APTR WaitPkt([M68kRegister(M68kRegister.A6)] APTR dos);
    [AmigaLvo(DosLvo.ReplyPkt)]
    internal static extern void ReplyPkt([M68kRegister(M68kRegister.A6)] APTR dos,
        [M68kRegister(M68kRegister.D1)] APTR packet, [M68kRegister(M68kRegister.D2)] int result1,
        [M68kRegister(M68kRegister.D3)] int result2);
    [AmigaLvo(DosLvo.CliInitRun)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern int CliInitRun([M68kRegister(M68kRegister.A6)] APTR dos,
        [M68kRegister(M68kRegister.A0)] APTR packet);
    [AmigaLvo(DosLvo.CliInitNewcli)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern int CliInitNewcli([M68kRegister(M68kRegister.A6)] APTR dos,
        [M68kRegister(M68kRegister.A0)] APTR packet);
    [AmigaLvo(DosLvo.Flush)] [return: M68kRegister(M68kRegister.D0)]
    internal static extern int Flush([M68kRegister(M68kRegister.A6)] APTR dos,
        [M68kRegister(M68kRegister.D1)] BPTR file);
}

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Amiga;
using CopperSharp.Compiler;
using CopperSharp.Sdk.Amiga;
using CopperStart.Dos;

namespace CopperOS.Shell.Dos;

/// <summary>Starts an independent Shell using public DOS process interfaces.</summary>
internal static class PublicShellNewProcessCore
{
    private const uint MessageBytes = 552;
    private const uint ShellStack = 65536;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private unsafe struct StartupMessage
    {
        public Message Message;
        public BPTR Input;
        public BPTR Output;
        public BPTR Startup;
        public int Stack;
        public APTR Owner;
        public fixed byte Prompt[256];
        public fixed byte Directory[256];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct ProcessTags
    {
        public TagItem Entry;
        public TagItem Cli;
        public TagItem Input;
        public TagItem Output;
        public TagItem CloseInput;
        public TagItem CloseOutput;
        public TagItem Stack;
        public TagItem Console;
        public TagItem Name;
        public TagItem FreeSegmentList;
        public TagItem ExitData;
        public TagItem End;
    }

    public static unsafe bool Start(APTR cli, ShellLaunchKind kind, APTR window,
        uint windowLength, APTR from, uint fromLength, APTR continuation, BPTR currentDirectory)
    {
        var dos = global::Amiga.Exec.OpenLibraryRaw("dos.library", 37);
        if (dos.IsNull) return false;
        var memory = new CopperSharpNativeDosPlatform();
        var task = global::Amiga.Exec.FindTask(CString.FromPointer(0));
        var process = (Process*)task.Raw;
        if (cli.IsNull || task.IsNull || !DosProcessCodec.IsMapped(ref memory, task) ||
            process->CommandLineInterface.Address != cli ||
            (kind != ShellLaunchKind.NewCli && kind != ShellLaunchKind.NewShell &&
             kind != ShellLaunchKind.Cli))
        {
            PublicShellFileServices.SetError(dos, DOS.Error.ObjectWrongType);
            global::Amiga.Exec.CloseLibrary(dos);
            return false;
        }
        var entry = APTR.ExportAddress("copperos.shell.new-process");
        var windowName = window;
        var actualWindowLength = windowLength;
        if (window.IsNull)
        {
            windowName = Text("CON:0/0/640/200/CopperOS Shell/CLOSE");
            actualWindowLength = Length(windowName);
        }
        var startupName = from;
        var actualFromLength = fromLength;
        if (from.IsNull)
        {
            startupName = Text("S:Shell-Startup");
            actualFromLength = Length(startupName);
        }
        var message = Allocate(MessageBytes);
        if (message.IsNull)
        {
            PublicShellFileServices.SetError(dos, DOS.Error.NoFreeStore);
            global::Amiga.Exec.CloseLibrary(dos);
            return false;
        }
        var packet = (StartupMessage*)message.Raw;
        var prompt = APTR.FromPointer((uint)packet->Prompt);
        var directory = APTR.FromPointer((uint)packet->Directory);
        DOS.Error failure;
        if (!PublicShellPromptServices.CopyTemplate(dos, cli, prompt, 256, out _) ||
            PublicShellPathVectors.GetCurrentDirName(dos, directory, 256) == 0 ||
            !ShellCliState.TryReadDefaultStack(ref memory, cli, out var defaultStack) || defaultStack < 0)
        {
            failure = (DOS.Error)PublicShellFileServices.GetError(dos);
            goto freeMessage;
        }
        var input = PublicShellFileServices.OpenInput(dos, windowName, actualWindowLength);
        if (input.IsNull)
        {
            failure = (DOS.Error)PublicShellFileServices.GetError(dos);
            goto freeMessage;
        }
        var handler = ((FileHandle*)input.Address.Raw)->Type;
        var oldConsole = BackgroundDosVectors.SetConsoleTask(dos, handler);
        var output = PublicShellFileServices.OpenOutput(dos, Text("*"), 1, 0);
        var openError = PublicShellFileServices.GetError(dos);
        _ = BackgroundDosVectors.SetConsoleTask(dos, oldConsole);
        if (output.IsNull)
        {
            failure = (DOS.Error)openError;
            goto closeInput;
        }
        // A missing startup file leaves the new Shell interactive, as with
        // the conventional optional S:Shell-Startup file.
        var startup = PublicShellFileServices.OpenInput(dos, startupName, actualFromLength);
        if (!PublicShellImageLease.Prepare(ref memory, dos, task, entry, out var image))
        {
            failure = (DOS.Error)PublicShellFileServices.GetError(dos);
            goto closeStreams;
        }
        var owner = APTR.Null;
        var reservation = APTR.Null;
        var ownerFailure = DOS.Error.None;
        var shell = new DosShellNativePlatform(APTR.Null);
        if (continuation.IsNotNull &&
            !PublicShellContinuationCore.Prepare(ref shell, cli, continuation, out owner, out reservation, out ownerFailure))
        {
            failure = ownerFailure;
            goto releaseImage;
        }
        var childDirectory = BPTR.Null;
        if (continuation.IsNotNull && currentDirectory.IsNotNull)
        {
            childDirectory = PublicShellPathVectors.DupLock(dos, currentDirectory);
            if (childDirectory.IsNull || PublicShellPathVectors.NameFromLock(dos, childDirectory, directory, 256) == 0)
            {
                failure = (DOS.Error)PublicShellFileServices.GetError(dos);
                if (childDirectory.IsNotNull) PublicShellPathVectors.UnLock(dos, childDirectory);
                goto releaseContinuation;
            }
        }
        packet->Message.Length = (ushort)MessageBytes;
        packet->Input = input;
        packet->Output = output;
        packet->Startup = startup;
        packet->Stack = defaultStack;
        packet->Owner = owner;
        ProcessTags tags = default;
        tags.Entry = image.IsNull ? TagItem.Create((uint)DosNewProcessTag.Entry, entry.Raw) :
            TagItem.Create((uint)DosNewProcessTag.SegmentList, image.Raw);
        tags.Cli = TagItem.Create((uint)DosNewProcessTag.Cli, 1);
        tags.Input = TagItem.Create((uint)DosNewProcessTag.Input, input.Raw);
        tags.Output = TagItem.Create((uint)DosNewProcessTag.Output, output.Raw);
        tags.CloseInput = TagItem.Create((uint)DosNewProcessTag.CloseInput, 1);
        tags.CloseOutput = TagItem.Create((uint)DosNewProcessTag.CloseOutput, 1);
        tags.Stack = TagItem.Create((uint)DosNewProcessTag.StackSize,
            defaultStack > ShellStack ? unchecked((uint)defaultStack) : ShellStack);
        tags.Console = TagItem.Create((uint)DosNewProcessTag.ConsoleTask, handler.Raw);
        tags.Name = TagItem.Create((uint)DosNewProcessTag.Name, owner.IsNull
            ? Text("CopperOS child Shell").Raw : PublicShellContinuationCore.TaskName(owner).Raw);
        tags.FreeSegmentList = TagItem.Create(image.IsNull ? (uint)UtilityTag.Ignore : (uint)DosNewProcessTag.FreeSegmentList, 1);
        tags.ExitData = TagItem.Create(image.IsNull ? (uint)UtilityTag.Ignore : (uint)DosNewProcessTag.ExitData, PublicShellWorkerStartup.NewShell);
        var child = PublicShellBackgroundCore.CreateChild(dos, TagItem.AddressOf(ref tags.Entry), childDirectory, out failure);
        if (child.IsNull) goto releaseContinuation;
        if (owner.IsNotNull) PublicShellTaskIdentity.Attach(child, reservation);
        global::Amiga.Exec.PutMsg(APTR.FromPointer((uint)&((Process*)child.Raw)->MessagePort), message);
        PublicShellFileServices.SetError(dos, DOS.Error.None);
        global::Amiga.Exec.CloseLibrary(dos);
        return true;

    releaseContinuation:
        if (owner.IsNotNull) _ = PublicShellContinuationCore.AbortLaunch(ref shell, cli, owner, reservation);
    releaseImage:
        PublicShellImageLease.Abort(dos, image);
    closeStreams:
        if (startup.IsNotNull) _ = PublicShellFileServices.Close(dos, startup);
        _ = PublicShellFileServices.Close(dos, output);
    closeInput:
        _ = PublicShellFileServices.Close(dos, input);
    freeMessage:
        Free(message, MessageBytes);
        PublicShellFileServices.SetError(dos, failure);
        global::Amiga.Exec.CloseLibrary(dos);
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    [M68kExport("copperos.shell.new-process")]
    [return: M68kRegister(M68kRegister.D0)]
    public static unsafe uint Worker()
    {
        var task = global::Amiga.Exec.FindTask(CString.FromPointer(0));
        var process = (Process*)task.Raw;
        if (task.IsNull) return 20;
        var port = APTR.FromPointer((uint)&process->MessagePort);
        _ = global::Amiga.Exec.WaitPort(port);
        var message = global::Amiga.Exec.GetMsg(port);
        if (message.IsNull) return 20;
        var packet = (StartupMessage*)message.Raw;
        var input = packet->Input;
        var output = packet->Output;
        var startup = packet->Startup;
        var stack = packet->Stack;
        var owner = packet->Owner;
        var memory = new CopperSharpNativeDosPlatform();
        var cli = process->CommandLineInterface.Address;
        var dos = global::Amiga.Exec.OpenLibraryRaw("dos.library", 37);
        var result = 20u;
        var continuationError = 0;
        if (dos.IsNotNull && cli.IsNotNull && DosCommandLineInterfaceCodec.IsMapped(ref memory, cli))
        {
            var reader = input;
            if (startup.IsNotNull) reader = startup;
            var commandLine = (CommandLineInterface*)cli.Raw;
            commandLine->StandardInput = input;
            commandLine->CurrentInput = reader;
            commandLine->StandardOutput = output;
            commandLine->CurrentOutput = output;
            commandLine->Interactive = -1;
            commandLine->Background = 0;
            _ = ShellCliState.TryWriteDefaultStack(ref memory, cli, stack);
            process->CurrentError = output;
            _ = NativeForegroundDosVectors.SelectInput(dos, reader);
            _ = NativeForegroundDosVectors.SelectOutput(dos, output);
            var prompt = APTR.FromPointer((uint)packet->Prompt);
            var directory = APTR.FromPointer((uint)packet->Directory);
            var ready = PublicShellPromptVectors.SetPrompt(dos, prompt) != 0 &&
                PublicShellPathVectors.SetCurrentDirName(dos, directory) != 0;
            Free(message, MessageBytes);
            message = APTR.Null;
            if (ready) result = DosShellNativeChildCore.RunFromInitializedCli(task, cli, startup.IsNotNull);
            if (owner.IsNotNull) continuationError = PublicShellFileServices.GetError(dos);
            var current = commandLine->CurrentInput;
            if (startup.IsNotNull && current == startup)
            {
                _ = NativeForegroundDosVectors.SelectInput(dos, input);
                commandLine->CurrentInput = input;
                _ = PublicShellFileServices.Close(dos, startup);
            }
        }
        else if (startup.IsNotNull && dos.IsNotNull)
            _ = PublicShellFileServices.Close(dos, startup);
        if (message.IsNotNull) Free(message, MessageBytes);
        if (dos.IsNotNull) global::Amiga.Exec.CloseLibrary(dos);
        PublicShellContinuationCore.Complete(owner, unchecked((int)result), continuationError);
        return result;
    }

    private static APTR Allocate(uint bytes) => APTR.FromPointer(global::Amiga.Exec.AllocMem(bytes,
        global::Amiga.Exec.MemoryFlags.Public | global::Amiga.Exec.MemoryFlags.Clear));
    private static void Free(APTR address, uint bytes)
    { if (address.IsNotNull) global::Amiga.Exec.FreeMem(address.Raw, bytes); }
    private static APTR Text(CString value) => APTR.FromPointer(CString.ToUInt32(value));
    private static uint Length(APTR text)
    { uint length = 0; while (APTR.ReadUInt8(text, (int)length) != 0) length++; return length; }
}

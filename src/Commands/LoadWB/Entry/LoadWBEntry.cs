using Amiga;
using CopperSharp.Sdk.Amiga;
using CopperOS.Commands.Native;
using CopperSharp.Compiler;

namespace CopperOS.Commands.Entries;

public static class LoadWBEntry
{
    [M68kEntryPoint]
    public static int Main()
    {
        var startup = NativeCommandStartup.ReceiveWorkbenchMessage();
        var library = Exec.OpenLibraryRaw("workbench.library", 36);
        var result = DOS.RETURN_FAIL;
        if (library.IsNotNull)
        {
            // Wait for the desktop's startup acknowledgement before EndCLI.
            // The minimal ROM CLI has no extra command path to transfer.
            if (WorkbenchStartup.Start(library.Raw, 2, 0) != 0) result = DOS.RETURN_OK;
            Exec.CloseLibrary(library);
        }
        return NativeCommandStartup.FinishWithoutDos(result, startup);
    }
}

// Private LoadWB V36 vector, kept local to the command.
[AmigaLibrary("workbench.library", AmigaLibraryBasePolicy.CallerProvided)]
internal static class WorkbenchStartup
{
    [AmigaLvo(-42)]
    [return: M68kRegister(M68kRegister.D0)]
    internal static extern uint Start([M68kRegister(M68kRegister.A6)] uint library,
        [M68kRegister(M68kRegister.D0)] uint flags, [M68kRegister(M68kRegister.D1)] uint path);
}

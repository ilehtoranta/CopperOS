using Amiga;

namespace CopperOS.Shell;

/// <summary>
/// Shared argument validation for no-argument Shell control commands.
/// </summary>
public static class ShellControlCommand
{
    public static int ExecuteNoArguments<TPlatform>(
        ref TPlatform platform,
        in CommandInvocation invocation,
        APTR tokenBuffer,
        uint tokenCapacity,
        ShellControlAction action)
        where TPlatform : struct, IShellPlatform
    {
        if (invocation.Cli.IsNull || tokenBuffer.IsNull || tokenCapacity == 0)
            return (int)ShellCommandResult.Fail;

        if (!ReadArgsCommandSupport.TryRead(ref platform, in invocation,
                tokenBuffer, tokenCapacity, ReadArgsCommandTemplate.Empty,
                EmptyReadArgsResultRecord.Size, out var resultArray, out var rdArgs))
            return (int)ShellCommandResult.Error;
        platform.FreeArgs(rdArgs);

        return platform.TryRequestShellControl(
                invocation.Cli,
                action,
                0)
            ? (int)ShellCommandResult.Ok
            : (int)ShellCommandResult.Fail;
    }
}

using Amiga;

namespace CopperOS.Shell;

/// <summary>
/// Shell-owned MorphOS <c>Why</c> command.
/// </summary>
public static class WhyCommand
{
    public static int Execute<TPlatform>(
        ref TPlatform platform,
        in CommandInvocation invocation,
        APTR tokenBuffer,
        uint tokenCapacity)
        where TPlatform : struct, IShellPlatform
    {
        if (invocation.Cli.IsNull || invocation.Output.IsNull ||
            tokenBuffer.IsNull || tokenCapacity == 0)
            return (int)ShellCommandResult.Fail;

        if (!ReadArgsCommandSupport.TryRead(ref platform, in invocation,
                tokenBuffer, tokenCapacity, ReadArgsCommandTemplate.Empty,
                EmptyReadArgsResultRecord.Size, out var resultArray, out var rdArgs))
            return (int)ShellCommandResult.Error;
        platform.FreeArgs(rdArgs);

        return platform.TryWriteWhy(invocation.Output, invocation.Cli)
            ? (int)ShellCommandResult.Warn
            : (int)ShellCommandResult.Fail;
    }
}

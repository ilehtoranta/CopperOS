using Amiga;

namespace CopperOS.Shell;

/// <summary>
/// Shell-owned MorphOS <c>Fault</c> command.
///
/// Numeric error codes are collected in caller-owned guest memory and handed
/// to DOS for translation. Keeping the error catalogue and formatting in DOS
/// avoids a second, potentially divergent host-side table.
/// </summary>
public static class FaultCommand
{
    public const uint MaximumErrorCodes = 256;

    public static int Execute<TPlatform>(
        ref TPlatform platform,
        in CommandInvocation invocation,
        APTR tokenBuffer,
        uint tokenCapacity,
        APTR errorCodeBuffer,
        uint errorCodeCapacity)
        where TPlatform : struct, IShellPlatform
        => ExecuteCore(ref platform, in invocation, tokenBuffer, tokenCapacity,
            errorCodeBuffer, errorCodeCapacity, false);

    internal static int ExecuteUsingReadArgs<TPlatform>(ref TPlatform platform,
        in CommandInvocation invocation, APTR tokenBuffer, uint tokenCapacity)
        where TPlatform : struct, IShellPlatform
        => ExecuteCore(ref platform, in invocation, tokenBuffer, tokenCapacity,
            APTR.Null, MaximumErrorCodes * ReadArgsLongValueRecord.Size, true);

    private static unsafe int ExecuteCore<TPlatform>(ref TPlatform platform,
        in CommandInvocation invocation, APTR tokenBuffer, uint tokenCapacity,
        APTR errorCodeBuffer, uint errorCodeCapacity, bool useReadArgsStorage)
        where TPlatform : struct, IShellPlatform
    {
        if (invocation.Output.IsNull || tokenBuffer.IsNull ||
            tokenCapacity == 0 ||
            errorCodeCapacity < ReadArgsLongValueRecord.Size ||
            errorCodeCapacity > MaximumErrorCodes * ReadArgsLongValueRecord.Size ||
            (!useReadArgsStorage && (errorCodeBuffer.IsNull ||
             errorCodeBuffer.Raw > uint.MaxValue - errorCodeCapacity ||
             !platform.IsMapped(errorCodeBuffer, errorCodeCapacity))))
            return (int)ShellCommandResult.Fail;

        if (!ReadArgsCommandSupport.TryRead(ref platform, in invocation,
                tokenBuffer, tokenCapacity, ReadArgsCommandTemplate.Fault,
                ReadArgsPointerResultRecord.Size, out var resultArray, out var rdArgs))
            return (int)ShellCommandResult.Error;

        if (!ReadArgsPointerResultRecordCodec.TryRead(ref platform,
                resultArray, out var parsed) || parsed.Value.IsNull)
        {
            platform.FreeArgs(rdArgs);
            return (int)ShellCommandResult.Error;
        }

        // ReadArgs owns both the pointer list and its numeric values until FreeArgs.
        // Flatten only each list slot already validated by the cursor; the next
        // pointer and terminal word remain intact. FreeArgs uses its allocation
        // chain, independently of these caller-owned result values.
        var codes = errorCodeBuffer;
        if (useReadArgsStorage) codes = parsed.Value;
        var codeCapacity = errorCodeCapacity / ReadArgsLongValueRecord.Size;
        var count = 0u;
        var result = ShellCommandResult.Error;
        while (true)
        {
            if (!ReadArgsPointerVector.TryRead(ref platform, parsed.Value, count, out var numberAddress))
            {
                result = ShellCommandResult.Fail;
                break;
            }
            if (numberAddress.IsNull)
            {
                if (count != 0) result = ShellCommandResult.Ok;
                break;
            }
            if (count >= codeCapacity) break;
            if (!ReadArgsLongValueRecordCodec.TryRead(ref platform,
                    numberAddress, out var errorCode))
            {
                result = ShellCommandResult.Fail;
                break;
            }
#if COPPEROS_NATIVE_SHELL
            ((ReadArgsLongValueRecord*)codes.Raw)[count].Value = errorCode.Value;
#else
            platform.WriteUInt32(codes, (int)(count * ReadArgsLongValueRecord.Size),
                unchecked((uint)errorCode.Value));
#endif
            count++;
        }
        if (!useReadArgsStorage || result != ShellCommandResult.Ok)
            platform.FreeArgs(rdArgs);
        if (result != ShellCommandResult.Ok) return (int)result;
        var written = platform.TryWriteFault(invocation.Output, codes, count);
        if (useReadArgsStorage) platform.FreeArgs(rdArgs);
        return written ? (int)ShellCommandResult.Ok : (int)ShellCommandResult.Fail;
    }
}

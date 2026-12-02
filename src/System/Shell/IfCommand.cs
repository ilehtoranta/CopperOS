using Amiga;

namespace CopperOS.Shell;

/// <summary>
/// Shell-owned MorphOS <c>If</c> command.
///
/// The documented option template is parsed by DOS.  The anonymous template
/// entry carries the left comparison operand; EQ/GT/GE and EXISTS carry their
/// keyword values.  Comparison and script-frame semantics remain DOS-owned.
/// </summary>
public static class IfCommand
{
    public static int Execute<TPlatform>(
        ref TPlatform platform,
        in CommandInvocation invocation,
        APTR tokenBuffer,
        uint tokenCapacity,
        APTR leftBuffer,
        uint leftCapacity,
        APTR rightBuffer,
        uint rightCapacity)
        where TPlatform : struct, IShellPlatform
    {
        if (invocation.Cli.IsNull || tokenBuffer.IsNull ||
            leftBuffer.IsNull || rightBuffer.IsNull || tokenCapacity == 0 ||
            leftCapacity == 0 || rightCapacity == 0 ||
            tokenBuffer.Raw > uint.MaxValue - tokenCapacity ||
            leftBuffer.Raw > uint.MaxValue - leftCapacity ||
            rightBuffer.Raw > uint.MaxValue - rightCapacity ||
            !platform.IsMapped(tokenBuffer, tokenCapacity) ||
            !platform.IsMapped(leftBuffer, leftCapacity) ||
            !platform.IsMapped(rightBuffer, rightCapacity))
            return (int)ShellCommandResult.Fail;

        if (!ReadArgsCommandSupport.TryRead(ref platform, in invocation,
                tokenBuffer, tokenCapacity, ReadArgsCommandTemplate.If,
                IfReadArgsResultRecord.Size, out var resultArray, out var rdArgs))
            return (int)ShellCommandResult.Error;

        if (!IfReadArgsResultRecordCodec.TryRead(ref platform,
                resultArray, out var parsed))
        {
            platform.FreeArgs(rdArgs);
            return (int)ShellCommandResult.Error;
        }

        // MorphOS selects the lowest supplied result threshold.
        var threshold = parsed.Warn != 0 ? (uint)ShellCommandResult.Warn :
            parsed.Error != 0 ? (uint)ShellCommandResult.Error :
            parsed.Fail != 0 ? (uint)ShellCommandResult.Fail : 0u;
        var left = parsed.Left;
        var right = parsed.Equal;
        var condition = ShellIfCondition.Equal;
        var comparisonCount = right.IsNotNull ? 1u : 0u;
        if (parsed.Greater.IsNotNull)
        {
            right = parsed.Greater;
            condition = ShellIfCondition.Greater;
            comparisonCount++;
        }
        if (parsed.GreaterEqual.IsNotNull)
        {
            right = parsed.GreaterEqual;
            condition = ShellIfCondition.GreaterEqual;
            comparisonCount++;
        }

        bool valid;
        if (threshold != 0)
        {
            condition = ShellIfCondition.PreviousResult;
            valid = left.IsNull && comparisonCount == 0 && parsed.Exists.IsNull;
        }
        else if (parsed.Exists.IsNotNull)
        {
            condition = ShellIfCondition.Exists;
            valid = left.IsNull && comparisonCount == 0;
            left = parsed.Exists;
        }
        else
        {
            valid = left.IsNotNull && comparisonCount == 1;
        }

        var leftLength = 0u;
        var rightLength = 0u;
        var prepared = valid &&
            (left.IsNull || ReadArgsCommandSupport.CopyCString(ref platform,
                left, leftBuffer, leftCapacity, out leftLength)) &&
            (right.IsNull || ReadArgsCommandSupport.CopyCString(ref platform,
                right, rightBuffer, rightCapacity, out rightLength));
        platform.FreeArgs(rdArgs);
        if (!prepared) return (int)ShellCommandResult.Error;

        var leftArgument = leftBuffer;
        if (left.IsNull) leftArgument = APTR.Null;
        var rightArgument = rightBuffer;
        if (right.IsNull) rightArgument = APTR.Null;
        return platform.TryEvaluateIf(
                invocation.Cli,
                (uint)condition,
                threshold,
                parsed.Not != 0 ? 1u : 0u,
                parsed.NoRequester != 0 ? 1u : 0u,
                parsed.Value != 0 ? 1u : 0u,
                leftArgument,
                leftLength,
                rightArgument,
                rightLength)
            ? (int)ShellCommandResult.Ok
            : (int)ShellCommandResult.Fail;
    }
}

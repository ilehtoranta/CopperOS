using Amiga;

namespace CopperOS.Shell;

/// <summary>
/// Bounded decimal parsing for command arguments and IF operands.
/// </summary>
public static class ShellNumberParser
{
    public static bool TryParseUnsigned<TPlatform>(
        ref TPlatform platform,
        APTR text,
        uint length,
        out uint value)
        where TPlatform : struct, IShellPlatform
    {
        value = 0;
        if (length == 0 || text.IsNull ||
            text.Raw > uint.MaxValue - length ||
            !platform.IsMapped(text, length))
            return false;

        for (uint index = 0; index < length; index++)
        {
            byte digit = platform.ReadUInt8(text, (int)index);
            if (digit < (byte)'0' || digit > (byte)'9')
                return false;
            uint valueDigit = (uint)(digit - (byte)'0');
            if (value > (uint.MaxValue - valueDigit) / 10)
                return false;
            value = value * 10 + valueDigit;
        }
        return true;
    }

    // Both operand spans have already been validated by the IF evaluator.
    internal static bool TryCompareSigned<TMemory>(ref TMemory memory,
        CONST_STRPTR left, uint leftLength, CONST_STRPTR right, uint rightLength,
        out int comparison) where TMemory : struct, IAmigaGuestMemory
    {
        comparison = 0;
        if (!TryParseSigned(ref memory, left, leftLength, out var leftValue) ||
            !TryParseSigned(ref memory, right, rightLength, out var rightValue))
            return false;
        comparison = leftValue == rightValue ? 0 : leftValue < rightValue ? -1 : 1;
        return true;
    }

    private static bool TryParseSigned<TMemory>(ref TMemory memory, CONST_STRPTR text,
        uint length, out int value) where TMemory : struct, IAmigaGuestMemory
    {
        value = 0;
        var first = memory.ReadUInt8(text.Address);
        var negative = first == (byte)'-';
        var index = negative || first == (byte)'+' ? 1u : 0u;
        if (index == length) return false;

        const uint limitBeforeLastDigit = 214_748_364;
        var lastDigit = negative ? 8u : 7u;
        var magnitude = 0u;
        for (; index < length; index++)
        {
            var digit = unchecked((uint)memory.ReadUInt8(text.Address, (int)index) - (byte)'0');
            if (digit > 9 || magnitude > limitBeforeLastDigit ||
                (magnitude == limitBeforeLastDigit && digit > lastDigit))
                return false;
            magnitude = magnitude * 10u + digit;
        }
        value = unchecked((int)(negative ? 0u - magnitude : magnitude));
        return true;
    }
}

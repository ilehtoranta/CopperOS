namespace CopperOS.Shell;

internal static class ShellDecimalText
{
    private const int MaximumDigits = 10;
    internal const int StorageBytes = MaximumDigits + 1;

    // The destination has StorageBytes available. Return the number of bytes written.
    internal static unsafe uint Write(byte* text, int value)
    {
        var number = unchecked((uint)value);
        if (value >= 0) return WriteUnsigned(text, number);
        *text = (byte)'-';
        return 1 + WriteUnsigned(text + 1, unchecked(0u - number));
    }

    internal static unsafe uint WriteUnsigned(byte* text, uint number)
    {
        var output = text;
        var end = text + MaximumDigits;
        var digit = end;
        // Generate the decimal suffix backwards, then move it to the prefix.
        do
        {
            var quotient = number / 10u;
            *--digit = (byte)('0' + (number - quotient * 10u));
            number = quotient;
        } while (number != 0);
        while (digit != end) *output++ = *digit++;
        return (uint)output - (uint)text;
    }
}

namespace CopperOS.Shell;

internal static class ShellDecimalText
{
    private const int MaximumDigits = 10;
    internal const int StorageBytes = MaximumDigits + 1;

    // The destination has StorageBytes available. Return the number of bytes written.
    internal static unsafe uint Write(byte* text, int value)
    {
        var output = text;
        var number = unchecked((uint)value);
        if (value < 0)
        {
            *output++ = (byte)'-';
            number = unchecked(0u - number);
        }
        var end = output + MaximumDigits;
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

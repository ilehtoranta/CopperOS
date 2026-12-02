using Amiga;

namespace CopperOS.Shell;

internal static class ShellCString
{
#if COPPEROS_NATIVE_SHELL
    // The native DOS memory platform clips a readable range at the end of
    // the address space. A C string must terminate inside the supplied range.
    internal static unsafe int Measure(CONST_STRPTR text, uint capacity)
    {
        if (text.IsNull) return -1;
        var available = uint.MaxValue - text.Raw;
        if (capacity > available) capacity = available;
        var first = (byte*)text.Raw;
        var end = first + capacity;
        for (var current = first; current != end; current++)
        {
            if (*current == 0) return (int)((uint)current - text.Raw);
        }
        return -1;
    }
#endif

    internal static unsafe byte* SkipPrefix(CONST_STRPTR text, CString prefix)
    {
        var current = (byte*)text.Raw;
        if (current == null) return null;
        var expected = (byte*)CString.ToUInt32(prefix);
        while (true)
        {
            var value = *expected++;
            if (value == 0) return current;
            if (*current++ != value) return null;
        }
    }
}

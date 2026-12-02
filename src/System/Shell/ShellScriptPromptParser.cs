using Amiga;
using System.Runtime.InteropServices;

namespace CopperOS.Shell;

/// <summary>Bounded view of the text portion of a CLI prompt template.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 8)]
public struct ShellScriptPromptTemplate
{
    public APTR Text;
    public uint Length;
}

/// <summary>Resumable position in a prompt template.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 4)]
public struct ShellScriptPromptCursor
{
    public uint Position;
}

/// <summary>The next kind of text found in a MorphOS prompt template.</summary>
public enum ShellScriptPromptSegmentKind : uint
{
    Literal = 0,
    Command = 1,
    End = 2,
}

/// <summary>One literal or backtick-delimited command span.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 16)]
public struct ShellScriptPromptSegment
{
    public ShellScriptPromptSegmentKind Kind;
    public APTR Text;
    public uint Length;
    public ShellScriptPromptCursor Next;
}

/// <summary>
/// Reads prompt templates without allocating or retaining parser state in a
/// managed object. Command spans are returned as source slices so DOS can
/// pass them through the normal Shell command pipeline.
/// </summary>
public static class ShellScriptPromptParser
{
    public const uint MaximumTemplateLength = byte.MaxValue;

    public static bool TryNext<TPlatform>(ref TPlatform platform,
        in ShellScriptPromptTemplate template,
        in ShellScriptPromptCursor cursor,
        out ShellScriptPromptSegment segment)
        where TPlatform : struct, IShellPlatform
        => TryNextCore(ref platform, in template, in cursor, MaximumTemplateLength,
            0, out segment);

    public static bool TryNextCommand<TPlatform>(ref TPlatform platform,
        in ShellScriptPromptTemplate template, in ShellScriptPromptCursor cursor,
        out ShellScriptPromptSegment segment)
        where TPlatform : struct, IShellPlatform
        => TryNextCore(ref platform, in template, in cursor,
            ShellTextParser.MaximumSourceLength, 1, out segment);

    private static bool TryNextCore<TPlatform>(ref TPlatform platform,
        in ShellScriptPromptTemplate template, in ShellScriptPromptCursor cursor,
        uint maximumLength, uint commandLine, out ShellScriptPromptSegment segment)
        where TPlatform : struct, IShellPlatform
    {
        if (template.Length > maximumLength ||
            cursor.Position > template.Length ||
            (template.Length != 0 &&
                (template.Text.IsNull ||
                 template.Text.Raw > uint.MaxValue - template.Length ||
                 !platform.IsMapped(template.Text, template.Length))))
        {
            segment = default;
            return false;
        }

        if (cursor.Position == template.Length)
        {
            segment.Kind = ShellScriptPromptSegmentKind.End;
            segment.Text = APTR.Null;
            segment.Length = 0;
            segment.Next = cursor;
            return true;
        }

        var start = cursor.Position;
        var isCommand = Read(ref platform, template.Text, start) == (byte)'`';
        if (isCommand) start++;

        var end = start;
        while (end < template.Length)
        {
            var value = Read(ref platform, template.Text, end);
            if (value == (byte)'`') break;
            if (commandLine != 0 && value == (byte)'*' && end + 1 < template.Length) end++;
            end++;
        }

        if (isCommand && end == template.Length)
        {
            segment = default;
            return false;
        }
        segment.Kind = isCommand ? ShellScriptPromptSegmentKind.Command : ShellScriptPromptSegmentKind.Literal;
        segment.Text = At(template.Text, start);
        segment.Length = end - start;
        segment.Next.Position = isCommand ? end + 1 : end;
        return true;
    }

    private static byte Read<TPlatform>(ref TPlatform platform, APTR text,
        uint position) where TPlatform : struct, IShellPlatform =>
        platform.ReadUInt8(text, unchecked((int)position));

    private static APTR At(APTR text, uint position) =>
        APTR.FromPointer(unchecked(text.Raw + position));
}

using Amiga;

namespace CopperOS.Shell;

/// <summary>Result of recognizing one bounded compound-command line.</summary>
public enum ShellScriptCompoundParseStatus : int
{
	NoOperator = 0,
	Operator = 1,
	Malformed = 2,
	Unmapped = 3,
}

/// <summary>Recognized binary Shell operator between two command slices.</summary>
public enum ShellScriptCompoundOperator : uint
{
	None = 0,
	ConditionalAnd = 1,
	OutputConcatenation = 2,
	Pipe = 3,
}

/// <summary>
/// Typed left/right command slices and operator identity for one recognized
/// MorphOS Shell compound operator. Offsets are represented as slices, not
/// exposed as positional parser results.
/// </summary>
public struct ShellScriptCompoundSplit
{
	public ShellScriptTextSlice First;
	public ShellScriptTextSlice Deferred;
	public ShellScriptCompoundOperator Operator;
}

/// <summary>
/// Bounded lexical scan for whitespace-delimited compound command operators.
/// Quotes, star escapes, and semicolon comments are respected before an
/// operator is recognized.
/// </summary>
public static class ShellScriptCompoundParser
{
	public static unsafe int SplitFirstOperator<TPlatform>(
		ref TPlatform platform,
		in ShellScriptTextSlice source,
		out ShellScriptCompoundSplit split)
		where TPlatform : struct, IShellPlatform
	{
		split = default;
		if (source.Length > ShellTextParser.MaximumSourceLength ||
			(source.Length != 0 && (source.Data.IsNull ||
			 source.Data.Raw > uint.MaxValue - source.Length ||
			 !platform.IsMapped(source.Data, source.Length))))
			return (int)ShellScriptCompoundParseStatus.Unmapped;

		var text = ShellTextBuffer.Bytes(ref platform, source.Data);
		uint quoted = 0;
		uint commentStart = source.Length;
		uint operatorStart = uint.MaxValue;
		uint operatorEnd = 0;
		for (uint position = 0; position < source.Length; position++)
		{
			var value = text[position];
			if (value == 0)
				return (int)ShellScriptCompoundParseStatus.Malformed;
			if (quoted == 0 && value == (byte)';')
			{
				commentStart = position;
				break;
			}
			if (value == (byte)'*')
			{
				if (++position >= source.Length || text[position] == 0)
					return (int)ShellScriptCompoundParseStatus.Malformed;
				continue;
			}
			if (value == (byte)'"')
			{
				quoted ^= 1;
				continue;
			}
			// After the first operator, keep checking quotes, escapes and comments.
			if (quoted != 0 || operatorStart != uint.MaxValue || value is not ((byte)'&' or (byte)'|'))
				continue;

			var next = position + 1;
			var doubled = next < source.Length && text[next] == value;
			if (!doubled && value == (byte)'&')
				continue;

			var end = doubled ? next + 1 : next;
			if (position == 0 || IsWhitespace(text[position - 1]))
			{
				var trailing = end == source.Length ? (byte)';' : text[end];
				if (trailing == (byte)';' || IsWhitespace(trailing))
				{
					operatorStart = position;
					operatorEnd = end;
				}
			}
			// A doubled operator is one token even when it is attached text.
			// Do not reinterpret its second character as a standalone pipe.
			position = end - 1;
		}

		if (quoted != 0)
			return (int)ShellScriptCompoundParseStatus.Malformed;
		if (operatorStart == uint.MaxValue)
		{
			split.First = source;
			return (int)ShellScriptCompoundParseStatus.NoOperator;
		}

		if (!TryTrim(ref platform, source.Data, 0, operatorStart, out split.First) ||
			!TryTrim(ref platform, source.Data, operatorEnd, commentStart, out split.Deferred))
		{
			split = default;
			return (int)ShellScriptCompoundParseStatus.Malformed;
		}

		split.Operator = text[operatorStart] == (byte)'&' ? ShellScriptCompoundOperator.ConditionalAnd :
			operatorEnd - operatorStart == 2 ? ShellScriptCompoundOperator.OutputConcatenation : ShellScriptCompoundOperator.Pipe;
		return (int)ShellScriptCompoundParseStatus.Operator;
	}

	private static unsafe bool TryTrim<TPlatform>(ref TPlatform platform,
		APTR source, uint start, uint end, out ShellScriptTextSlice slice)
		where TPlatform : struct, IShellPlatform
	{
		var text = ShellTextBuffer.Bytes(ref platform, source);
		while (start < end && IsWhitespace(text[start])) start++;
		while (start < end && IsWhitespace(text[end - 1])) end--;
		slice.Data = APTR.FromPointer(source.Raw + start);
		slice.Length = end - start;
		return start < end;
	}

	private static bool IsWhitespace(byte value) =>
		value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
}

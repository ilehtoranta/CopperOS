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
	public static int SplitFirstOperator<TPlatform>(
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

		uint quoted = 0;
		uint commentStart = source.Length;
		uint operatorStart = uint.MaxValue;
		uint operatorEnd = 0;
		var compoundOperator = ShellScriptCompoundOperator.None;
		for (uint position = 0; position < source.Length; position++)
		{
			var value = Read(ref platform, source.Data, position);
			if (value == 0)
				return (int)ShellScriptCompoundParseStatus.Malformed;
			if (quoted == 0 && value == (byte)';')
			{
				commentStart = position;
				break;
			}
			if (value == (byte)'*')
			{
				if (position + 1 >= source.Length ||
					Read(ref platform, source.Data, position + 1) == 0)
					return (int)ShellScriptCompoundParseStatus.Malformed;
				position++;
				continue;
			}
			if (value == (byte)'"')
			{
				quoted ^= 1;
				continue;
			}
			if (quoted != 0 || value is not ((byte)'&' or (byte)'|'))
				continue;

			var next = position + 1;
			var doubled = next < source.Length && Read(ref platform, source.Data, next) == value;
			if (!doubled && value == (byte)'&')
				continue;

			var end = doubled ? next + 1 : next;
			if (operatorStart == uint.MaxValue &&
				(position == 0 || IsWhitespace(Read(ref platform, source.Data, position - 1))))
			{
				var trailing = end == source.Length ? (byte)';' : Read(ref platform, source.Data, end);
				if (trailing == (byte)';' || IsWhitespace(trailing))
				{
					operatorStart = position;
					operatorEnd = end;
					compoundOperator = value == (byte)'&' ? ShellScriptCompoundOperator.ConditionalAnd :
						doubled ? ShellScriptCompoundOperator.OutputConcatenation : ShellScriptCompoundOperator.Pipe;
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

		var first = Trim(ref platform, source.Data, 0, operatorStart);
		var deferred = Trim(ref platform, source.Data, operatorEnd, commentStart);
		if (first.Length == 0 || deferred.Length == 0)
			return (int)ShellScriptCompoundParseStatus.Malformed;

		split.First = first;
		split.Deferred = deferred;
		split.Operator = compoundOperator;
		return (int)ShellScriptCompoundParseStatus.Operator;
	}

	private static ShellScriptTextSlice Trim<TPlatform>(ref TPlatform platform,
		APTR source, uint start, uint end) where TPlatform : struct, IShellPlatform
	{
		while (start < end && IsWhitespace(Read(ref platform, source, start))) start++;
		while (start < end && IsWhitespace(Read(ref platform, source, end - 1))) end--;
		return new ShellScriptTextSlice(APTR.FromPointer(source.Raw + start), end - start);
	}

	private static byte Read<TPlatform>(ref TPlatform platform, APTR source,
		uint position) where TPlatform : struct, IShellPlatform =>
		platform.ReadUInt8(source, unchecked((int)position));

	private static bool IsWhitespace(byte value) =>
		value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
}

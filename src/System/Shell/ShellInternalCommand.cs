using System.Runtime.InteropServices;
using Amiga;

namespace CopperOS.Shell;

/// <summary>Internal Shell command identities from the frozen MorphOS inventory.</summary>
public enum ShellInternalCommand : int
{
    Unknown = 0, Alias, Ask, CD, Cls, Echo, Else, EndCLI, EndIf, EndShell,
    EndSkip, Failat, Fault, Get, Getenv, If, Lab, NewCLI, NewShell, Path,
    Prompt, Quit, Resident, Run, Set, Setenv, Skip, Stack, Unalias, Unset,
    Unsetenv, Why,
}

/// <summary>Resolves internal command names before resident or filesystem lookup.</summary>
public static class ShellInternalCommandResolver
{
	private const uint MaximumCommandIdentity = 31;

    private const uint CaseBit = 0x20;
    private const uint PackedCaseBits = 0x20202020;

    // Eight name bytes and a big-endian length occupy one twelve-byte
    // entry. Identity order is also the case-insensitive lookup order.
    private const string CommandNames =
        "Alias\0\0\0\0\0\0\u0005" +
        "Ask\0\0\0\0\0\0\0\0\u0003" +
        "CD\0\0\0\0\0\0\0\0\0\u0002" +
        "Cls\0\0\0\0\0\0\0\0\u0003" +
        "Echo\0\0\0\0\0\0\0\u0004" +
        "Else\0\0\0\0\0\0\0\u0004" +
        "EndCLI\0\0\0\0\0\u0006" +
        "EndIf\0\0\0\0\0\0\u0005" +
        "EndShell\0\0\0\u0008" +
        "EndSkip\0\0\0\0\u0007" +
        "Failat\0\0\0\0\0\u0006" +
        "Fault\0\0\0\0\0\0\u0005" +
        "Get\0\0\0\0\0\0\0\0\u0003" +
        "Getenv\0\0\0\0\0\u0006" +
        "If\0\0\0\0\0\0\0\0\0\u0002" +
        "Lab\0\0\0\0\0\0\0\0\u0003" +
        "NewCLI\0\0\0\0\0\u0006" +
        "NewShell\0\0\0\u0008" +
        "Path\0\0\0\0\0\0\0\u0004" +
        "Prompt\0\0\0\0\0\u0006" +
        "Quit\0\0\0\0\0\0\0\u0004" +
        "Resident\0\0\0\u0008" +
        "Run\0\0\0\0\0\0\0\0\u0003" +
        "Set\0\0\0\0\0\0\0\0\u0003" +
        "Setenv\0\0\0\0\0\u0006" +
        "Skip\0\0\0\0\0\0\0\u0004" +
        "Stack\0\0\0\0\0\0\u0005" +
        "Unalias\0\0\0\0\u0007" +
        "Unset\0\0\0\0\0\0\u0005" +
        "Unsetenv\0\0\0\u0008" +
        "Why\0\0\0\0\0\0\0\0\u0003";

    public static unsafe ShellInternalCommand Resolve<TPlatform>(
        ref TPlatform platform, APTR name, uint length)
        where TPlatform : struct, IShellPlatform
    {
        if (name.IsNull || length == 0 || length > 8 ||
            name.Raw > uint.MaxValue - length || !platform.IsMapped(name, length))
            return ShellInternalCommand.Unknown;

        // Fold the bounded token once. Read bytes so odd addresses and
        // tokens ending at the last mapped byte work on a 68000.
        var firstWord = 0u;
        var secondWord = 0u;
        for (var index = 0u; index < length; index++)
        {
#if COPPEROS_NATIVE_SHELL
            var value = (uint)((byte*)name.Raw)[index];
#else
            var value = (uint)platform.ReadUInt8(name, (int)index);
#endif
            var folded = value | CaseBit;
            if (value != 0 && unchecked(folded - (uint)'a') > 'z' - 'a')
                return ShellInternalCommand.Unknown;

            var shift = (int)((3 - (index & 3)) * 8);
            if (index < 4)
                firstWord |= folded << shift;
            else
                secondWord |= folded << shift;
        }

        // Match the supplied length and retain the first match for a prefix.
        // Within these letter-only names, setting bit 5 folds case and makes
        // the zero padding compare identically on both sides.
        var firstMask = length < 4 ? uint.MaxValue << (int)((4 - length) * 8) : uint.MaxValue;
        var secondMask = length > 4 ? uint.MaxValue << (int)((8 - length) * 8) : 0u;
#if COPPEROS_NATIVE_SHELL
        var names = (ShellInternalCommandNameRecord*)CString.ToUInt32(CommandNames);
#endif
        var low = 0;
        var high = (int)MaximumCommandIdentity;
        var found = ShellInternalCommand.Unknown;
        while (low < high)
        {
            var middle = (low + high) >> 1;
#if COPPEROS_NATIVE_SHELL
            ref readonly var record = ref names[middle];
#else
            var record = ReadNameRecord(middle);
#endif
            var first = (record.FirstWord | PackedCaseBits) & firstMask;
            var second = (record.SecondWord | PackedCaseBits) & secondMask;
            if (first < firstWord || (first == firstWord && second < secondWord))
            {
                low = middle + 1;
            }
            else
            {
                if (first == firstWord && second == secondWord)
                    found = (ShellInternalCommand)(middle + 1);
                high = middle;
            }
        }
        return found;
    }

	/// <summary>
	/// Resolves a command only when DOS says its CLI-owned built-in is active.
	/// An inactive internal name continues through ordinary resident/file lookup.
	/// </summary>
	public static ShellInternalCommand ResolveAvailable<TPlatform>(
		ref TPlatform platform, APTR cli, APTR name, uint length)
		where TPlatform : struct, IShellPlatform
	{
		if (cli.IsNull) return ShellInternalCommand.Unknown;
		var command = Resolve(ref platform, name, length);
		if (command == ShellInternalCommand.Unknown ||
			!platform.TryGetInternalCommandEnabled(cli, (uint)command,
				out var enabled) || enabled > 1 || enabled == 0)
			return ShellInternalCommand.Unknown;
		return command;
	}

	/// <summary>
	/// Writes the active internal command names as one name per line. MorphOS
	/// classifies these as internal rather than SYSTEM resident components, so
	/// they are omitted from a SYSTEM-only listing.
	/// </summary>
	public static bool WriteResidentNames<TPlatform>(ref TPlatform platform,
		APTR cli, BPTR output, uint systemOnly)
		where TPlatform : struct, IShellPlatform
	{
		if (cli.IsNull || output.IsNull || systemOnly > 1) return false;
		if (systemOnly != 0) return true;
		for (var identity = 1u; identity <= MaximumCommandIdentity; identity++)
		{
			if (!TryGetNameRecord((ShellInternalCommand)identity, out var name))
				return false;
			if (!platform.TryGetInternalCommandEnabled(cli, identity,
				out var enabled) || enabled > 1) return false;
			if (enabled == 0) continue;
			for (var index = 0u; index < name.Length; index++)
			{
				var packed = index < 4 ? name.FirstWord : name.SecondWord;
				var shift = unchecked((int)(24 - (index & 3) * 8));
				var value = unchecked((byte)(packed >> shift));
				if (platform.WriteByte(output, value) < 0) return false;
			}
			if (platform.WriteByte(output, (byte)'\n') < 0) return false;
		}
		return true;
	}

	/// <summary>Gets the allocation-free display name for one command identity.</summary>
	public static unsafe bool TryGetNameRecord(ShellInternalCommand command,
		out ShellInternalCommandNameRecord name)
	{
		var index = unchecked((uint)command - 1);
		if (index >= MaximumCommandIdentity)
		{
			name = default;
			return false;
		}

#if COPPEROS_NATIVE_SHELL
		var names = (ShellInternalCommandNameRecord*)CString.ToUInt32(CommandNames);
		name = names[index];
#else
		name = ReadNameRecord((int)index);
#endif
		return true;
	}

#if !COPPEROS_NATIVE_SHELL
    private static ShellInternalCommandNameRecord ReadNameRecord(int index)
    {
        var offset = index * 12;
        return new ShellInternalCommandNameRecord(ReadWord(offset), ReadWord(offset + 4), CommandNames[offset + 11]);
    }

    private static uint ReadWord(int offset) =>
        (uint)CommandNames[offset] << 24 | (uint)CommandNames[offset + 1] << 16 |
        (uint)CommandNames[offset + 2] << 8 | CommandNames[offset + 3];
#endif
}

/// <summary>Two packed words and a byte count for allocation-free command names.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 12)]
public readonly struct ShellInternalCommandNameRecord
{
	public ShellInternalCommandNameRecord(uint firstWord, uint secondWord,
		uint length)
	{
		FirstWord = firstWord;
		SecondWord = secondWord;
		Length = length;
	}

	public uint FirstWord { get; }
	public uint SecondWord { get; }
	public uint Length { get; }
}

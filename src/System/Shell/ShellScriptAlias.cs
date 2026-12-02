using System.Runtime.CompilerServices;
using Amiga;

namespace CopperOS.Shell;

/// <summary>
/// Caller-owned buffer for one bounded command-alias expansion. Alias lookup,
/// replacement storage, and recursive-depth policy remain with DOS/CLI.
/// </summary>
public struct ShellScriptAliasWorkspace
{
    public ShellScriptAliasWorkspace(APTR line, uint capacity)
    {
        Line = line;
        Capacity = capacity;
    }

	public APTR Line
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		readonly get;
		set;
	}
	public uint Capacity
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		readonly get;
		set;
	}

    public readonly bool IsEnabled => !Line.IsNull && Capacity >= 2;
}

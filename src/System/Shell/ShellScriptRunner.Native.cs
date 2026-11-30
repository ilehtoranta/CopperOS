using Amiga;
using CopperStart.Dos;

namespace CopperOS.Shell;

public static partial class ShellScriptRunnerCodec
{
	// The caller decides which fields to validate for the current operation.
	internal static unsafe ShellScriptRunnerRecord* GetMappedStorage<TMemory>(
		ref TMemory memory, APTR record) where TMemory : struct, IAmigaGuestMemory =>
		record.IsNotNull && record.Raw <= uint.MaxValue - Size && memory.IsMapped(record, Size)
			? (ShellScriptRunnerRecord*)record.Raw : null;

	// The native runner owns this record for the current process. Callers
	// that need values across a command or a DOS call take a snapshot.
	internal static unsafe ShellScriptRunnerRecord* GetNative(
		ref CopperSharpNativeDosPlatform memory, APTR record)
	{
		if (record.IsNull || !memory.IsMapped(record, Size)) return null;
		var runner = (ShellScriptRunnerRecord*)record.Raw;
		return runner->Magic == Magic && runner->Version == Version &&
			ValidFields(ref memory, in *runner) ? runner : null;
	}

	internal static unsafe bool Initialize(ref CopperSharpNativeDosPlatform memory,
		APTR record, in ShellScriptRunnerRecord value)
	{
		if (!Valid(ref memory, record, in value)) return false;
		var runner = (ShellScriptRunnerRecord*)record.Raw;
		*runner = value;
		runner->Version = Version;
		runner->Magic = Magic;
		return true;
	}

	internal static unsafe bool TryRead(ref CopperSharpNativeDosPlatform memory,
		APTR record, out ShellScriptRunnerRecord value)
	{
		var runner = GetNative(ref memory, record);
		if (runner == null)
		{
			value = default;
			return false;
		}
		value = *runner;
		return true;
	}

	internal static unsafe bool TrySetState(ref CopperSharpNativeDosPlatform memory,
		APTR record, ShellScriptRunnerState state, int result, uint steps)
	{
		if (!ValidState(state)) return false;
		var runner = GetNative(ref memory, record);
		if (runner == null) return false;
		runner->State = state;
		runner->Result = result;
		runner->Steps = steps;
		return true;
	}

	internal static unsafe bool TrySetTemporaryInput(ref CopperSharpNativeDosPlatform memory,
		APTR record, BPTR input, APTR path, uint pathLength)
	{
		if (input.IsNull || !ValidTemporaryPath(ref memory, path, pathLength)) return false;
		var runner = GetNative(ref memory, record);
		if (runner == null || runner->ScriptTemporaryPath != path ||
			(runner->InputOwned == 2 && !ShellCommandSource.IsValid(ref memory, input))) return false;
		runner->Input = input;
		runner->ScriptTemporaryPathLength = pathLength;
		return true;
	}

	internal static unsafe bool TrySetInput(ref CopperSharpNativeDosPlatform memory,
		APTR record, BPTR input, uint inputOwned, uint temporaryPathLength)
	{
		if (input.IsNull || inputOwned > 1 || temporaryPathLength >= 256) return false;
		var runner = GetNative(ref memory, record);
		if (runner == null || (inputOwned == 0 && runner->PromptTemplate.IsNull &&
			!AllowsBorrowedInputWithoutPrompt(ref memory, runner->Frame))) return false;
		runner->Input = input;
		runner->InputOwned = inputOwned;
		runner->ScriptTemporaryPathLength = temporaryPathLength;
		return true;
	}

	internal static unsafe bool TrySetPromptCapture(ref CopperSharpNativeDosPlatform memory,
		APTR record, APTR path, uint pathLength, BPTR input)
	{
		var runner = GetNative(ref memory, record);
		if (runner == null || runner->PromptTemplate.IsNull ||
			path.Raw != runner->ScriptTemporaryPath.Raw + PromptCapturePathOffset ||
			!ValidTemporaryPath(ref memory, path, pathLength)) return false;
		runner->PromptCaptureInput = input;
		runner->PromptCapturePathLength = pathLength;
		return true;
	}
}

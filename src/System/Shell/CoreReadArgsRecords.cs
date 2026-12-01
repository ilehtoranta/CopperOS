/*
- Copyright (C) 2026 Ilkka Lehtoranta
- SPDX-License-Identifier: MIT
*/

using System.Runtime.InteropServices;
using Amiga;

namespace CopperOS.Shell;

[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct ResidentReadArgsResultRecord
{
	internal const uint Size = 9 * sizeof(uint);

	internal APTR Name;
	internal APTR File;
	internal APTR Alias;
	internal uint Remove;
	internal uint Add;
	internal uint Replace;
	internal uint Force;
	internal uint System;
	internal uint Defer;
}

internal static class ResidentReadArgsResultRecordCodec
{
	internal static unsafe bool TryRead<TPlatform>(ref TPlatform platform,
		APTR address, out ResidentReadArgsResultRecord record)
		where TPlatform : struct, IShellPlatform
	{
#if COPPEROS_NATIVE_SHELL
		if (ShellReadArgsResultCursorCodec.IsMappedRecord(ref platform, address, ResidentReadArgsResultRecord.Size))
		{
			record = *(ResidentReadArgsResultRecord*)address.Raw;
			return true;
		}
		record = default;
		return false;
#else
		record = default;
		if (!ShellReadArgsResultCursorCodec.TryCreate(ref platform, address,
			ResidentReadArgsResultRecord.Size, out var cursor) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.Name) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.File) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.Alias) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Remove) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Add) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Replace) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Force) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.System) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Defer) ||
			!ShellReadArgsResultCursorCodec.IsComplete(cursor))
		{
			record = default;
			return false;
		}
		return true;
#endif
	}
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct RunReadArgsResultRecord
{
	internal const uint Size = 5 * sizeof(uint);

	internal uint Detach;
	internal uint Quiet;
	internal APTR Stack;
	internal APTR Priority;
	internal APTR Command;
}

internal static class RunReadArgsResultRecordCodec
{
	internal static unsafe bool TryRead<TPlatform>(ref TPlatform platform,
		APTR address, out RunReadArgsResultRecord record)
		where TPlatform : struct, IShellPlatform
	{
#if COPPEROS_NATIVE_SHELL
		if (ShellReadArgsResultCursorCodec.IsMappedRecord(ref platform, address, RunReadArgsResultRecord.Size))
		{
			record = *(RunReadArgsResultRecord*)address.Raw;
			return true;
		}
		record = default;
		return false;
#else
		record = default;
		if (!ShellReadArgsResultCursorCodec.TryCreate(ref platform, address,
			RunReadArgsResultRecord.Size, out var cursor) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Detach) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Quiet) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.Stack) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.Priority) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.Command) ||
			!ShellReadArgsResultCursorCodec.IsComplete(cursor))
		{
			record = default;
			return false;
		}
		return true;
#endif
	}
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct PathReadArgsResultRecord
{
	internal const uint Size = 6 * sizeof(uint);

	internal APTR Paths;
	internal uint Add;
	internal uint Show;
	internal uint Reset;
	internal uint Remove;
	internal uint Quiet;
}

internal static class PathReadArgsResultRecordCodec
{
	internal static unsafe bool TryRead<TPlatform>(ref TPlatform platform,
		APTR address, out PathReadArgsResultRecord record)
		where TPlatform : struct, IShellPlatform
	{
#if COPPEROS_NATIVE_SHELL
		if (ShellReadArgsResultCursorCodec.IsMappedRecord(ref platform, address, PathReadArgsResultRecord.Size))
		{
			record = *(PathReadArgsResultRecord*)address.Raw;
			return true;
		}
		record = default;
		return false;
#else
		record = default;
		if (!ShellReadArgsResultCursorCodec.TryCreate(ref platform, address,
			PathReadArgsResultRecord.Size, out var cursor) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.Paths) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Add) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Show) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Reset) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Remove) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.Quiet) ||
			!ShellReadArgsResultCursorCodec.IsComplete(cursor))
		{
			record = default;
			return false;
		}
		return true;
#endif
	}
}

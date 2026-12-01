/*
- Copyright (C) 2026 Ilkka Lehtoranta
- SPDX-License-Identifier: MIT
*/

using System.Runtime.InteropServices;
using Amiga;

namespace CopperOS.Shell;

// DOS ReadArgs stores each Echo template result as one ULONG-sized slot.
// Keep the semantic field order here so Echo does not depend on positional
// offsets into that result array.
[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct EchoReadArgsResultRecord
{
	internal const uint Size = 20;

	internal APTR MessageList;
	internal uint NoLine;
	internal APTR First;
	internal APTR Length;
	internal APTR To;
}

internal static class EchoReadArgsResultRecordCodec
{
	internal static unsafe bool TryRead<TPlatform>(ref TPlatform platform,
		APTR address, out EchoReadArgsResultRecord record)
		where TPlatform : struct, IShellPlatform
	{
#if COPPEROS_NATIVE_SHELL
		if (ShellReadArgsResultCursorCodec.IsMappedRecord(ref platform, address, EchoReadArgsResultRecord.Size))
		{
			record = *(EchoReadArgsResultRecord*)address.Raw;
			return true;
		}
		record = default;
		return false;
#else
		record = default;
		if (!ShellReadArgsResultCursorCodec.TryCreate(ref platform, address,
			EchoReadArgsResultRecord.Size, out var cursor) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.MessageList) ||
			!ShellReadArgsResultCursorCodec.TryReadUInt32(ref platform,
				ref cursor, out record.NoLine) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.First) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.Length) ||
			!ShellReadArgsResultCursorCodec.TryReadPointer(ref platform,
				ref cursor, out record.To) ||
			!ShellReadArgsResultCursorCodec.IsComplete(cursor))
		{
			record = default;
			return false;
		}
		return true;
#endif
	}
}

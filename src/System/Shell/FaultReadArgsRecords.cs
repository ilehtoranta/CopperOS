/*
- Copyright (C) 2026 Ilkka Lehtoranta
- SPDX-License-Identifier: MIT
*/

using System.Runtime.InteropServices;
using Amiga;

namespace CopperOS.Shell;

[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct FaultErrorCodeBuffer
{
	internal APTR Base;
	internal uint CapacityBytes;
	internal uint Count;
}

internal static class FaultErrorCodeBufferCodec
{
	internal static bool TryCreate<TPlatform>(ref TPlatform platform,
		APTR address, uint capacityBytes, out FaultErrorCodeBuffer buffer)
		where TPlatform : struct, IShellPlatform
	{
		buffer = default;
		if (address.IsNull || capacityBytes < sizeof(uint) ||
			address.Raw > uint.MaxValue - capacityBytes ||
			!platform.IsMapped(address, capacityBytes)) return false;
		buffer.Base = address;
		buffer.CapacityBytes = capacityBytes;
		return true;
	}

	internal static unsafe bool TryAppend<TPlatform>(ref TPlatform platform,
		ref FaultErrorCodeBuffer buffer, uint value)
		where TPlatform : struct, IShellPlatform
	{
		if (buffer.Base.IsNull || buffer.Count >=
			buffer.CapacityBytes / sizeof(uint) ||
			buffer.Count >= uint.MaxValue / sizeof(uint)) return false;
#if COPPEROS_NATIVE_SHELL
		*(uint*)(buffer.Base.Raw + buffer.Count * sizeof(uint)) = value;
#else
		platform.WriteUInt32(buffer.Base, unchecked((int)(buffer.Count * sizeof(uint))), value);
#endif
		buffer.Count++;
		return true;
	}
}

using System.Runtime.CompilerServices;
using Amiga;

namespace CopperOS.Shell;

/// <summary>Byte access to mapped Shell text, including odd addresses.</summary>
internal static class ShellTextBuffer
{
#if COPPEROS_NATIVE_SHELL
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static unsafe byte* Bytes<TPlatform>(ref TPlatform platform, APTR address)
        where TPlatform : struct, IAmigaGuestMemory => (byte*)address.Raw;
#else
    // Host fixtures address the same byte strings through the guest memory boundary.
    internal static GuestBytes<TPlatform> Bytes<TPlatform>(ref TPlatform platform, APTR address)
        where TPlatform : struct, IAmigaGuestMemory => new(ref platform, address);

    internal readonly ref struct GuestBytes<TPlatform> where TPlatform : struct, IAmigaGuestMemory
    {
        private readonly ref TPlatform _platform;
        private readonly APTR _address;

        internal GuestBytes(ref TPlatform platform, APTR address)
        {
            _platform = ref platform;
            _address = address;
        }

        public byte this[uint index]
        {
            get => _platform.ReadUInt8(_address, (int)index);
            set => _platform.WriteUInt8(_address, (int)index, value);
        }
    }
#endif
}

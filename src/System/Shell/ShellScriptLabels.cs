using Amiga;
#if COPPEROS_NATIVE_SHELL
using System.Runtime.InteropServices;
#endif

namespace CopperOS.Shell;

/// <summary>Guest-resident position for one named script label.</summary>
public struct ShellScriptLabelState
{
    public APTR Parent;
    public APTR Name;
    public uint NameLength;
    public uint Line;
    public uint Offset;
}

/// <summary>Codec for one fixed-width label record.</summary>
public static class ShellScriptLabelCodec
{
    public const uint Magic = 0x5343_4C42;
    public const uint Version = 1;
    public const uint Size = 28;

#if COPPEROS_NATIVE_SHELL
    [StructLayout(LayoutKind.Sequential, Pack = 2, Size = (int)Size)]
    private struct LabelRecord
    {
        public uint Magic;
        public uint Version;
        public ShellScriptLabelState State;
    }

    private static unsafe LabelRecord* GetRecord(APTR record) => (LabelRecord*)record.Raw;
#endif

    public static unsafe bool Initialize<TPlatform>(
        ref TPlatform platform,
        APTR record,
        in ShellScriptLabelState initial)
        where TPlatform : struct, IShellPlatform
    {
        if (!ValidName(ref platform, initial.Name, initial.NameLength) ||
            record.IsNull || !platform.IsMapped(record, Size))
            return false;
#if COPPEROS_NATIVE_SHELL
        var label = GetRecord(record);
        label->State.Parent = initial.Parent;
        label->State.Name = initial.Name;
        label->State.NameLength = initial.NameLength;
        label->State.Line = initial.Line;
        label->State.Offset = initial.Offset;
        label->Version = Version;
        label->Magic = Magic;
#else
        platform.WriteUInt32(record, 0, Magic);
        platform.WriteUInt32(record, 4, Version);
        platform.WriteUInt32(record, 8, initial.Parent.Raw);
        platform.WriteUInt32(record, 12, initial.Name.Raw);
        platform.WriteUInt32(record, 16, initial.NameLength);
        platform.WriteUInt32(record, 20, initial.Line);
        platform.WriteUInt32(record, 24, initial.Offset);
#endif
        return true;
    }

    public static unsafe bool TryRead<TPlatform>(
        ref TPlatform platform,
        APTR record,
        out ShellScriptLabelState state)
        where TPlatform : struct, IShellPlatform
    {
        state = default;
        if (record.IsNull || !platform.IsMapped(record, Size) || !HasMappedHeader(ref platform, record))
            return false;
#if COPPEROS_NATIVE_SHELL
        var label = GetRecord(record);
        state.Parent = label->State.Parent;
        state.Name = label->State.Name;
        state.NameLength = label->State.NameLength;
        state.Line = label->State.Line;
        state.Offset = label->State.Offset;
#else
        state.Parent = APTR.FromPointer(platform.ReadUInt32(record, 8));
        state.Name = APTR.FromPointer(platform.ReadUInt32(record, 12));
        state.NameLength = platform.ReadUInt32(record, 16);
        state.Line = platform.ReadUInt32(record, 20);
        state.Offset = platform.ReadUInt32(record, 24);
#endif
        return ValidName(ref platform, state.Name, state.NameLength);
    }

    private static unsafe bool HasMappedHeader<TMemory>(ref TMemory memory, APTR record)
        where TMemory : struct, IAmigaGuestMemory
    {
#if COPPEROS_NATIVE_SHELL
        var label = GetRecord(record);
        return label->Magic == Magic && label->Version == Version;
#else
        return memory.ReadUInt32(record, 0) == Magic && memory.ReadUInt32(record, 4) == Version;
#endif
    }

    // The allocation header proves that the label and its trailing bytes are mapped.
    internal static unsafe bool TryReadMappedOwnedLink<TMemory>(ref TMemory memory, APTR record,
        uint expectedNameLength, out APTR parent) where TMemory : struct, IAmigaGuestMemory
    {
        parent = APTR.Null;
        if (!HasMappedHeader(ref memory, record)) return false;
#if COPPEROS_NATIVE_SHELL
        var label = GetRecord(record);
        var nameLength = label->State.NameLength;
        var name = label->State.Name;
#else
        var nameLength = memory.ReadUInt32(record, 16);
        var name = APTR.FromPointer(memory.ReadUInt32(record, 12));
#endif
        if (nameLength == 0 || nameLength != expectedNameLength || name.Raw != record.Raw + Size)
            return false;
        parent = ReadMappedParent(ref memory, record);
        return true;
    }

    internal static unsafe APTR ReadMappedParent<TMemory>(ref TMemory memory, APTR record)
        where TMemory : struct, IAmigaGuestMemory
    {
#if COPPEROS_NATIVE_SHELL
        return GetRecord(record)->State.Parent;
#else
        return APTR.FromPointer(memory.ReadUInt32(record, 8));
#endif
    }

    public static bool NamesEqualNoCase<TPlatform>(
        ref TPlatform platform,
        APTR first,
        uint firstLength,
        APTR second,
        uint secondLength)
        where TPlatform : struct, IShellPlatform
    {
        if (!ValidName(ref platform, first, firstLength) ||
            !ValidName(ref platform, second, secondLength) ||
            firstLength != secondLength)
            return false;
        for (var index = 0u; index < firstLength; index++)
        {
#if COPPEROS_NATIVE_SHELL
            var left = Lower(APTR.ReadUInt8(first, unchecked((int)index)));
            var right = Lower(APTR.ReadUInt8(second, unchecked((int)index)));
#else
            var left = Lower(platform.ReadUInt8(first, (int)index));
            var right = Lower(platform.ReadUInt8(second, (int)index));
#endif
            if (left != right)
                return false;
        }
        return true;
    }

    private static bool ValidName<TPlatform>(
        ref TPlatform platform,
        APTR name,
        uint length)
        where TPlatform : struct, IShellPlatform =>
        !name.IsNull && length != 0 &&
        name.Raw <= uint.MaxValue - length &&
        platform.IsMapped(name, length);

    private static byte Lower(byte value) => value is >= (byte)'A' and <=
        (byte)'Z' ? (byte)(value + 32) : value;
}

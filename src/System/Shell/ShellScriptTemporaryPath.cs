using Amiga;

namespace CopperOS.Shell;

/// <summary>Builds a bounded, invocation-unique Execute work-file path.</summary>
public static class ShellScriptTemporaryPath
{
    private const string ExecutePrefix = "T:Execute.";
    private const string PromptPrefix = "T:Prompt.";
    private const uint ExecutePrefixLength = 10;
    private const uint PromptPrefixLength = 9;
    private const uint HexDigits = 8;
    private const uint PromptPathLength = PromptPrefixLength + HexDigits;

    public static bool TryBuild<TPlatform>(ref TPlatform platform, APTR frame,
        APTR destination, uint capacity, out uint length)
        where TPlatform : struct, IShellPlatform =>
        TryBuildPath(ref platform, frame, destination, capacity, false, out length);

    /// <summary>Builds a prompt-capture path distinct from Execute work files.</summary>
    public static bool TryBuildPrompt<TPlatform>(ref TPlatform platform,
        APTR frame, APTR destination, uint capacity, out uint length)
        where TPlatform : struct, IShellPlatform =>
        TryBuildPath(ref platform, frame, destination, capacity, true, out length);

    private static unsafe bool TryBuildPath<TPlatform>(ref TPlatform platform,
        APTR frame, APTR destination, uint capacity, bool prompt, out uint length)
        where TPlatform : struct, IShellPlatform
    {
        length = 0;
        var prefixLength = prompt ? PromptPrefixLength : ExecutePrefixLength;
        var pathLength = prefixLength + HexDigits;
        if (frame.IsNull || destination.IsNull || capacity <= pathLength ||
            !platform.IsMapped(destination, capacity)) return false;

#if COPPEROS_NATIVE_SHELL
        var prefix = prompt ? CString.ToUInt32(PromptPrefix) : CString.ToUInt32(ExecutePrefix);
        global::Amiga.Exec.CopyMem(APTR.FromPointer(prefix), destination, prefixLength);
        var bytes = (byte*)destination.Raw;
        bytes[pathLength] = 0;
#else
        var prefix = prompt ? PromptPrefix : ExecutePrefix;
        for (var index = 0; index < (int)prefixLength; index++)
            platform.WriteUInt8(destination, index, (byte)prefix[index]);
        platform.WriteUInt8(destination, (int)pathLength, 0);
#endif
        var value = frame.Raw;
        for (var index = pathLength; index != prefixLength;)
        {
            var digit = (byte)(value & 15);
            var character = (byte)(digit < 10 ? '0' + digit : 'A' + digit - 10);
            --index;
#if COPPEROS_NATIVE_SHELL
            bytes[index] = character;
#else
            platform.WriteUInt8(destination, (int)index, character);
#endif
            value >>= 4;
        }
        length = pathLength;
        return true;
    }

    /// <summary>Uses the volume's T directory when T: is not assigned.</summary>
    public static bool TrySelectPromptDirectory<TPlatform>(ref TPlatform platform,
        APTR path, uint capacity, ref uint length)
        where TPlatform : struct, IShellPackedCommandPathPlatform
    {
        if (path.IsNull || length != PromptPathLength || capacity <= length + 1 ||
            path.Raw > uint.MaxValue - capacity || !platform.IsMapped(path, capacity) ||
            platform.ReadUInt8(path, 0) != (byte)'T' || platform.ReadUInt8(path, 1) != (byte)':')
            return false;
        if (!platform.TryEnterPathRequesters(1, out var process, out var window)) return false;
        var saved = platform.ReadUInt8(path, 2);
        platform.WriteUInt8(path, 2, 0);
        var directory = platform.LockPathDirectory(path);
        var error = platform.GetPathError();
        platform.WriteUInt8(path, 2, saved);
        if (directory.IsNotNull) platform.ReleasePathLock(directory);
        platform.ExitPathRequesters(process, window);
        if (directory.IsNull && error != (int)DOS.Error.ObjectNotFound &&
            error != (int)DOS.Error.DeviceNotMounted)
        { platform.SetPathError(error); return false; }
        if (directory.IsNull)
        {
            // Include the terminator when moving the original filename.
            for (var i = length + 1; i > 2; i--)
                platform.WriteUInt8(path, (int)i, platform.ReadUInt8(path, (int)i - 1));
            platform.WriteUInt8(path, 0, (byte)':');
            platform.WriteUInt8(path, 1, (byte)'T');
            platform.WriteUInt8(path, 2, (byte)'/');
            length++;
        }
        platform.SetPathError(0);
        return true;
    }
}

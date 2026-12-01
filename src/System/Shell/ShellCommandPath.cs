using Amiga;

namespace CopperOS.Shell;

/// <summary>Operations needed to own a CLI's public PathLock nodes and locks.</summary>
public interface IShellCommandPathPlatform : IAmigaGuestMemory
{
    APTR AllocatePathNode();
    void FreePathNode(APTR node);
    BPTR DuplicatePathLock(BPTR directory);
    void ReleasePathLock(BPTR directory);
    bool TrySamePathLock(BPTR first, BPTR second, out bool same);
}

/// <summary>Public DOS operations for resolving a packed Path command.</summary>
public interface IShellPackedCommandPathPlatform : IShellCommandPathPlatform
{
    bool TryEnterPathRequesters(uint quiet, out APTR process, out APTR previousWindow);
    void ExitPathRequesters(APTR process, APTR previousWindow);
    BPTR LockPathDirectory(APTR name);
    int GetPathError();
    void SetPathError(int error);
}

public enum ShellCommandPathFailure
{
    None, Invalid, Missing, NoMemory, Full, Platform,
}

/// <summary>Cursor for a CLI path, including cycle detection.</summary>
public struct ShellCommandPathCursor
{
    public ShellCommandPathCursor(BPTR head) { Current = head; Slow = head; Fast = head; }
    public BPTR Current;
    internal BPTR Slow;
    internal BPTR Fast;
}

/// <summary>Operations on the public DOS CLI command-path lock list.</summary>
public static unsafe class ShellCommandPath
{
    /// <summary>
    /// Returns the next node and directory lock without taking ownership of
    /// either. A zero, overflowing, or unmapped node is rejected.
    /// </summary>
    public static bool TryReadNode<TMemory>(ref TMemory memory, BPTR node,
        out BPTR next, out BPTR directory) where TMemory : struct, IAmigaGuestMemory
    {
        next = BPTR.Null;
        directory = BPTR.Null;
        var address = MappedNodeAddress(ref memory, node);
        if (address.IsNull) return false;
#if COPPEROS_NATIVE_SHELL
        var entry = (PathLock*)address.Raw;
        next = entry->Next;
        directory = entry->Lock;
#elif COPPEROS_PACKAGED_SDK
        var entry = DosPathLockCodec.Read(ref memory, address);
        next = entry.Next;
        directory = entry.Lock;
#else
        next = DosPathLockCodec.ReadNext(ref memory, address);
        directory = DosPathLockCodec.ReadLock(ref memory, address);
#endif
        return true;
    }

    private static APTR MappedNodeAddress<TMemory>(ref TMemory memory, BPTR node)
        where TMemory : struct, IAmigaGuestMemory
    {
#if COPPEROS_NATIVE_SHELL
        // A valid BPTR already supplies the four-byte alignment of PathLock.
        if (node.IsNull || node.Raw > ((uint.MaxValue - PathLock.Size) >> 2)) return APTR.Null;
        var address = node.Address;
        return memory.IsMapped(address, PathLock.Size) ? address : APTR.Null;
#else
        if (node.Raw > (uint.MaxValue >> 2)) return APTR.Null;
        var address = node.Address;
        return address.Raw <= uint.MaxValue - PathLock.Size &&
            DosPathLockCodec.IsMapped(ref memory, address) ? address : APTR.Null;
#endif
    }

    private static bool TryReadNext<TMemory>(ref TMemory memory, BPTR node, out BPTR next)
        where TMemory : struct, IAmigaGuestMemory
    {
        next = BPTR.Null;
        var address = MappedNodeAddress(ref memory, node);
        if (address.IsNull) return false;
#if COPPEROS_NATIVE_SHELL
        next = ((PathLock*)address.Raw)->Next;
#elif COPPEROS_PACKAGED_SDK
        next = DosPathLockCodec.Read(ref memory, address).Next;
#else
        next = DosPathLockCodec.ReadNext(ref memory, address);
#endif
        return true;
    }

    /// <summary>Advances a borrowed path cursor without imposing a list length limit.</summary>
    public static bool TryAdvance<TMemory>(ref TMemory memory, ref ShellCommandPathCursor cursor,
        out BPTR directory) where TMemory : struct, IAmigaGuestMemory
    {
        directory = BPTR.Null;
        if (cursor.Current.IsNull ||
            !TryReadNode(ref memory, cursor.Current, out var next, out directory) || directory.IsNull)
            return false;
        if (cursor.Fast.IsNotNull)
        {
            if (!TryReadNext(ref memory, cursor.Fast, out var fast)) return false;
            if (fast.IsNotNull && !TryReadNext(ref memory, fast, out fast)) return false;
            if (!TryReadNext(ref memory, cursor.Slow, out var slow)) return false;
            if (fast.IsNotNull && fast == slow) return false;
            cursor.Fast = fast;
            cursor.Slow = slow;
        }
        cursor.Current = next;
        return true;
    }

    /// <summary>
    /// Replaces, extends, or removes entries from a CLI path. The requested
    /// list is borrowed; the new CLI list owns independently duplicated locks
    /// and nodes. Failure leaves the CLI and its original list unchanged.
    /// The caller serializes access to the CLI and owns its existing list;
    /// requested nodes and lock handles must be independent of that list.
    /// </summary>
    public static bool TryUpdate<TPlatform>(ref TPlatform platform, APTR cli,
        BPTR requested, uint operation)
        where TPlatform : struct, IShellCommandPathPlatform =>
        TryUpdate(ref platform, cli, requested, operation, out _);

    public static bool TryUpdate<TPlatform>(ref TPlatform platform, APTR cli,
        BPTR requested, uint operation, out ShellCommandPathFailure failure)
        where TPlatform : struct, IShellCommandPathPlatform
    {
        failure = ShellCommandPathFailure.Invalid;
        if (cli.IsNull || operation > PathCommand.OperationRemove ||
            !DosCommandLineInterfaceCodec.IsMapped(ref platform, cli)) return false;
#if COPPEROS_NATIVE_SHELL
        var commandLine = (CommandLineInterface*)cli.Raw;
        var previous = commandLine->CommandDirectory;
#else
        var previous = DosCommandLineInterfaceCodec.ReadCommandDirectory(ref platform, cli);
#endif
        if (!Validate(ref platform, previous) || !Validate(ref platform, requested) ||
            !Disjoint(ref platform, previous, requested)) return false;

        if (operation == PathCommand.OperationRemove)
        {
            var cursor = requested;
            while (cursor.IsNotNull)
            {
                if (!TryReadNode(ref platform, cursor, out var next, out var directory)) return false;
                if (!Contains(ref platform, previous, directory, out var found))
                { failure = ShellCommandPathFailure.Platform; return false; }
                if (!found) { failure = ShellCommandPathFailure.Missing; return false; }
                cursor = next;
            }
        }

        var candidate = BPTR.Null;
        var tail = APTR.Null;
        var source = operation == PathCommand.OperationReset ? BPTR.Null : previous;
        while (source.IsNotNull)
        {
            if (!TryReadNode(ref platform, source, out var next, out var directory))
            { failure = ShellCommandPathFailure.Invalid; return Fail(ref platform, candidate); }
            var include = true;
            if (operation == PathCommand.OperationRemove &&
                !Contains(ref platform, requested, directory, out include))
            { failure = ShellCommandPathFailure.Platform; return Fail(ref platform, candidate); }
            if (operation == PathCommand.OperationRemove) include = !include;
            if (include && !Append(ref platform, directory, ref candidate, ref tail, out failure))
                return Fail(ref platform, candidate);
            source = next;
        }
        if (operation != PathCommand.OperationRemove)
        {
            source = requested;
            while (source.IsNotNull)
            {
                if (!TryReadNode(ref platform, source, out var next, out var directory))
                { failure = ShellCommandPathFailure.Invalid; return Fail(ref platform, candidate); }
                if (!Contains(ref platform, candidate, directory, out var present))
                { failure = ShellCommandPathFailure.Platform; return Fail(ref platform, candidate); }
                if (!present && !Append(ref platform, directory, ref candidate, ref tail, out failure))
                    return Fail(ref platform, candidate);
                source = next;
            }
        }
#if COPPEROS_NATIVE_SHELL
        commandLine->CommandDirectory = candidate;
#else
        DosCommandLineInterfaceCodec.WriteCommandDirectory(ref platform, cli, candidate);
#endif
        ReleaseValidated(ref platform, previous);
        failure = ShellCommandPathFailure.None;
        return true;
    }

    /// <summary>Resolves packed names and applies a Path command transaction.</summary>
    public static bool TryUpdatePacked<TPlatform>(ref TPlatform platform, APTR cli,
        APTR paths, uint bytes, uint count, uint operation, uint quiet)
        where TPlatform : struct, IShellPackedCommandPathPlatform
    {
        if (cli.IsNull || operation > PathCommand.OperationRemove || quiet > 1 ||
            bytes > PathCommand.MaximumPathBytes ||
            (count == 0 && bytes != 0) ||
            (count != 0 && (paths.IsNull || bytes == 0 || paths.Raw > uint.MaxValue - bytes ||
                !platform.IsMapped(paths, bytes))) || !ValidPacked(ref platform, paths, bytes, count))
        {
            platform.SetPathError((int)DOS.Error.ObjectWrongType);
            return false;
        }
        if (!platform.TryEnterPathRequesters(quiet, out var process, out var previousWindow))
        {
            platform.SetPathError((int)DOS.Error.ObjectWrongType);
            return false;
        }
        var head = BPTR.Null;
        var tail = APTR.Null;
        uint position = 0;
#if COPPEROS_NATIVE_SHELL
        var packed = (byte*)paths.Raw;
#endif
        var error = 0;
        for (var index = 0u; index < count; index++)
        {
            var name = APTR.FromPointer(paths.Raw + position);
#if COPPEROS_NATIVE_SHELL
            while (packed[position++] != 0) { }
#else
            while (platform.ReadUInt8(paths, unchecked((int)position++)) != 0) { }
#endif
            var directory = platform.LockPathDirectory(name);
            if (directory.IsNull)
            {
                error = platform.GetPathError();
                if (error == 0) error = (int)DOS.Error.ObjectWrongType;
                break;
            }
            if (!AppendOwnedLock(ref platform, directory, ref head, ref tail))
            {
                error = (int)DOS.Error.NoFreeStore;
                break;
            }
        }
        platform.ExitPathRequesters(process, previousWindow);
        if (error == 0 && !TryUpdate(ref platform, cli, head, operation, out var failure))
        {
            error = failure switch
            {
                ShellCommandPathFailure.Missing => (int)DOS.Error.ObjectNotFound,
                ShellCommandPathFailure.NoMemory => (int)DOS.Error.NoFreeStore,
                ShellCommandPathFailure.Full => (int)DOS.Error.BufferOverflow,
                ShellCommandPathFailure.Platform => platform.GetPathError(),
                _ => (int)DOS.Error.ObjectWrongType,
            };
            if (error == 0) error = (int)DOS.Error.ObjectWrongType;
        }
        ReleaseValidated(ref platform, head);
        platform.SetPathError(error);
        return error == 0;
    }

    private static bool ValidPacked<TPlatform>(ref TPlatform platform, APTR paths,
        uint bytes, uint count) where TPlatform : struct, IAmigaGuestMemory
    {
        uint position = 0;
#if COPPEROS_NATIVE_SHELL
        var packed = (byte*)paths.Raw;
#endif
        for (var index = 0u; index < count; index++)
        {
            var start = position;
#if COPPEROS_NATIVE_SHELL
            while (position < bytes && packed[position] != 0) position++;
#else
            while (position < bytes && platform.ReadUInt8(paths, unchecked((int)position)) != 0)
                position++;
#endif
            if (position == start || position == bytes) return false;
            position++;
        }
        return position == bytes;
    }

    private static bool Validate<TPlatform>(ref TPlatform platform, BPTR head)
        where TPlatform : struct, IShellCommandPathPlatform
    {
        var start = head;
        var walk = new ShellCommandPathCursor(head);
        while (walk.Current.IsNotNull)
        {
            if (!TryAdvance(ref platform, ref walk, out _)) return false;
        }
        while (start.IsNotNull)
        {
            if (!TryReadNode(ref platform, start, out var next, out var firstLock) ||
                !DisjointFromNode(ref platform, start, firstLock, next)) return false;
            start = next;
        }
        return true;
    }

    private static bool Disjoint<TPlatform>(ref TPlatform platform, BPTR first, BPTR second)
        where TPlatform : struct, IShellCommandPathPlatform
    {
        var current = first;
        while (current.IsNotNull)
        {
            if (!TryReadNode(ref platform, current, out var nextFirst, out var firstLock) ||
                !DisjointFromNode(ref platform, current, firstLock, second)) return false;
            current = nextFirst;
        }
        return true;
    }

    private static bool DisjointFromNode<TPlatform>(ref TPlatform platform, BPTR node,
        BPTR directory, BPTR head) where TPlatform : struct, IShellCommandPathPlatform
    {
        var cursor = head;
        while (cursor.IsNotNull)
        {
            if (NodesOverlap(node, cursor) ||
                !TryReadNode(ref platform, cursor, out var next, out var otherLock) ||
                directory == otherLock) return false;
            cursor = next;
        }
        return true;
    }

    private static bool NodesOverlap(BPTR first, BPTR second) =>
        first.Raw >= second.Raw ? first.Raw - second.Raw < 2 : second.Raw - first.Raw < 2;

    private static bool Contains<TPlatform>(ref TPlatform platform, BPTR head,
        BPTR directory, out bool found) where TPlatform : struct, IShellCommandPathPlatform
    {
        found = false;
        var cursor = head;
        while (cursor.IsNotNull)
        {
            if (!TryReadNode(ref platform, cursor, out var next, out var item) ||
                !platform.TrySamePathLock(item, directory, out var same)) return false;
            if (same) { found = true; return true; }
            cursor = next;
        }
        return true;
    }

    private static bool Append<TPlatform>(ref TPlatform platform, BPTR directory,
        ref BPTR head, ref APTR tail, out ShellCommandPathFailure failure)
        where TPlatform : struct, IShellCommandPathPlatform
    {
        failure = ShellCommandPathFailure.NoMemory;
        var copy = platform.DuplicatePathLock(directory);
        if (copy.IsNull || !AppendOwnedLock(ref platform, copy, ref head, ref tail)) return false;
        failure = ShellCommandPathFailure.None;
        return true;
    }

    private static bool AppendOwnedLock<TPlatform>(ref TPlatform platform, BPTR directory,
        ref BPTR head, ref APTR tail) where TPlatform : struct, IShellCommandPathPlatform
    {
        var node = platform.AllocatePathNode();
        if (node.Raw > uint.MaxValue - PathLock.Size || !DosPathLockCodec.IsMapped(ref platform, node))
        {
            if (node.IsNotNull) platform.FreePathNode(node);
            platform.ReleasePathLock(directory);
            return false;
        }
#if COPPEROS_NATIVE_SHELL
        var entry = (PathLock*)node.Raw;
        entry->Next = BPTR.Null;
        entry->Lock = directory;
#else
        DosPathLockCodec.Write(ref platform, node, new PathLock { Next = BPTR.Null, Lock = directory });
#endif
        var link = BPTR.FromAddress(node);
        if (tail.IsNull) head = link;
        else
        {
#if COPPEROS_NATIVE_SHELL
            ((PathLock*)tail.Raw)->Next = link;
#elif COPPEROS_PACKAGED_SDK
            var entry = DosPathLockCodec.Read(ref platform, tail);
            entry.Next = link;
            DosPathLockCodec.Write(ref platform, tail, in entry);
#else
            DosPathLockCodec.WriteNext(ref platform, tail, link);
#endif
        }
        tail = node;
        return true;
    }

    private static bool Fail<TPlatform>(ref TPlatform platform, BPTR candidate)
        where TPlatform : struct, IShellCommandPathPlatform
    {
        ReleaseValidated(ref platform, candidate);
        return false;
    }

    private static void ReleaseValidated<TPlatform>(ref TPlatform platform, BPTR head)
        where TPlatform : struct, IShellCommandPathPlatform
    {
        var cursor = head;
        while (cursor.IsNotNull)
        {
            var node = cursor.Address;
#if COPPEROS_NATIVE_SHELL
            var entry = (PathLock*)node.Raw;
            cursor = entry->Next;
            var directory = entry->Lock;
#else
            var entry = DosPathLockCodec.Read(ref platform, node);
            cursor = entry.Next;
            var directory = entry.Lock;
#endif
            platform.ReleasePathLock(directory);
            platform.FreePathNode(node);
        }
    }
}

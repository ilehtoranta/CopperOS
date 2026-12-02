using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Amiga;

namespace CopperOS.Shell;

/// <summary>Parsed command-stream redirection targets.</summary>
public struct ShellRedirectionSpec
{
    public ShellRedirectionSpec(
        APTR inputPath,
        uint inputLength,
        APTR outputPath,
        uint outputLength,
        uint outputAppend,
        APTR errorPath,
        uint errorLength,
        uint errorAppend)
    {
        InputPath = inputPath;
        InputLength = inputLength;
        OutputPath = outputPath;
        OutputLength = outputLength;
        OutputAppend = outputAppend;
        ErrorPath = errorPath;
        ErrorLength = errorLength;
        ErrorAppend = errorAppend;
    }

    public APTR InputPath
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set;
    }
    public uint InputLength
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set;
    }
    public APTR OutputPath
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set;
    }
    public uint OutputLength
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set;
    }
    public uint OutputAppend
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set;
    }
    public APTR ErrorPath
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set;
    }
    public uint ErrorLength
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set;
    }
    public uint ErrorAppend
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set;
    }
    /// <summary>One when <c>*&lt;&gt;</c> routes errors to standard output.</summary>
    public uint ErrorToOutput
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set;
    }

    public readonly bool HasInput => InputPath.IsNotNull && InputLength != 0;
    public readonly bool HasOutput => OutputPath.IsNotNull && OutputLength != 0;
    public readonly bool HasErrorPath => ErrorPath.IsNotNull && ErrorLength != 0;
    public readonly bool HasError => HasErrorPath || ErrorToOutput != 0;
    public readonly bool IsEmpty => !HasInput && !HasOutput && !HasError;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ShellRedirectionBuffer
{
    internal APTR Address;
    internal uint Capacity;
}

/// <summary>Caller-owned buffers used while parsing one command line.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct ShellRedirectionWorkspace
{
    internal ShellRedirectionBuffer _command;
    internal ShellRedirectionBuffer _input;
    internal ShellRedirectionBuffer _output;
    internal ShellRedirectionBuffer _error;

    public ShellRedirectionWorkspace(
        APTR command,
        uint commandCapacity,
        APTR inputPath,
        uint inputCapacity,
        APTR outputPath,
        uint outputCapacity,
        APTR errorPath,
        uint errorCapacity)
    {
        Command = command;
        CommandCapacity = commandCapacity;
        InputPath = inputPath;
        InputCapacity = inputCapacity;
        OutputPath = outputPath;
        OutputCapacity = outputCapacity;
        ErrorPath = errorPath;
        ErrorCapacity = errorCapacity;
    }

    public APTR Command
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _command.Address;
        set => _command.Address = value;
    }
    public uint CommandCapacity
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _command.Capacity;
        set => _command.Capacity = value;
    }
    public APTR InputPath
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _input.Address;
        set => _input.Address = value;
    }
    public uint InputCapacity
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _input.Capacity;
        set => _input.Capacity = value;
    }
    public APTR OutputPath
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _output.Address;
        set => _output.Address = value;
    }
    public uint OutputCapacity
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _output.Capacity;
        set => _output.Capacity = value;
    }
    public APTR ErrorPath
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _error.Address;
        set => _error.Address = value;
    }
    public uint ErrorCapacity
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _error.Capacity;
        set => _error.Capacity = value;
    }

    public readonly bool IsEnabled => !Command.IsNull && CommandCapacity >= 2;
}

/// <summary>Temporary stream handles opened for one command.</summary>
public struct ShellRedirectionHandles
{
    public BPTR Input;
    public BPTR Output;
    public BPTR Error;
    public uint Owned;
}

/// <summary>
/// Allocation-free parser for the bounded Shell redirection subset:
/// <c>&lt;</c>, <c>&gt;</c>, <c>&gt;&gt;</c>, <c>*&gt;</c>, <c>*&gt;&gt;</c>,
/// and <c>*&lt;&gt;</c>.
/// Operators inside quotes or after a semicolon comment are ordinary text.
/// </summary>
public static class ShellRedirectionParser
{
    public static bool Parse<TPlatform>(
        ref TPlatform platform,
        APTR source,
        uint sourceLength,
        in ShellRedirectionWorkspace workspace,
        out ShellRedirectionSpec spec,
        out uint commandLength)
        where TPlatform : struct, IAmigaGuestMemory =>
        ParseCore(ref platform, source, sourceLength, in workspace, 0, false,
            out spec, out commandLength);

    /// <summary>Parses only redirections preceding a Run child command.</summary>
    public static bool ParseRunLeading<TPlatform>(
        ref TPlatform platform, APTR source, uint sourceLength,
        uint argumentOffset, in ShellRedirectionWorkspace workspace,
        out ShellRedirectionSpec spec, out uint commandLength)
        where TPlatform : struct, IAmigaGuestMemory =>
        ParseCore(ref platform, source, sourceLength, in workspace, argumentOffset,
            true, out spec, out commandLength);

    private static bool ParseCore<TPlatform>(
        ref TPlatform platform, APTR source, uint sourceLength,
        in ShellRedirectionWorkspace workspace, uint argumentOffset,
        bool leadingOnly, out ShellRedirectionSpec spec, out uint commandLength)
        where TPlatform : struct, IAmigaGuestMemory
    {
        spec = default;
        commandLength = 0;
        if ((leadingOnly && argumentOffset > sourceLength) ||
            !ValidSource(ref platform, source, sourceLength) ||
            !ValidWorkspace(ref platform, in workspace) ||
            (sourceLength != 0 &&
             (RangesOverlap(source, sourceLength, workspace._command.Address,
                     workspace._command.Capacity) ||
              RangesOverlap(source, sourceLength, workspace._input.Address,
                     workspace._input.Capacity) ||
              RangesOverlap(source, sourceLength, workspace._output.Address,
                     workspace._output.Capacity) ||
              RangesOverlap(source, sourceLength, workspace._error.Address,
                     workspace._error.Capacity))))
            return false;

        var parsed = default(ParsedTargets);
        uint errorToOutput = 0;
        var quote = false;
        var position = 0u;
        var written = 0u;
        while (position < sourceLength)
        {
            var value = platform.ReadUInt8(source, (int)position);
            if (value == 0)
                return false;
            var kind = RedirectionKind.None;
            uint operatorLength = 0;
            uint append = 0;
            if (value == '<')
            {
                kind = RedirectionKind.Input;
                operatorLength = 1;
            }
            else if (value == '>')
            {
                kind = RedirectionKind.Output;
                operatorLength = 1;
            }
            else if (value == '*' && position + 1 < sourceLength)
            {
                var next = platform.ReadUInt8(source, (int)position + 1);
                if (next == '>')
                {
                    kind = RedirectionKind.Error;
                    operatorLength = 2;
                }
                else if (next == '<' && position + 2 < sourceLength &&
                    platform.ReadUInt8(source, (int)position + 2) == '>')
                {
                    kind = RedirectionKind.ErrorToOutput;
                    operatorLength = 3;
                }
            }

            // After Run's leading redirects, leave the child command untouched.
            if ((leadingOnly && position >= argumentOffset &&
                 kind == RedirectionKind.None && !IsWhitespace(value)) ||
                (value == ';' && !quote))
            {
                var remaining = sourceLength - position;
                var available = workspace._command.Capacity - written;
                var count = remaining < available ? remaining : available;
                if (count != 0)
                    platform.Copy(APTR.FromPointer(source.Raw + position),
                        APTR.FromPointer(workspace._command.Address.Raw + written), count);
                if (count != remaining)
                    return false;
                written += count;
                break;
            }

            if (value == '"')
                quote = !quote;
            if (kind != RedirectionKind.None)
            {
                if (quote || (position != 0 && !IsWhitespace(
                        platform.ReadUInt8(source, (int)position - 1))))
                    kind = RedirectionKind.None;
                else if ((kind == RedirectionKind.Output || kind == RedirectionKind.Error) &&
                    position + operatorLength < sourceLength &&
                    platform.ReadUInt8(source, (int)(position + operatorLength)) == '>')
                {
                    append = 1;
                    operatorLength++;
                }
            }

            if (kind == RedirectionKind.None)
            {
                if (!CopyByte(ref platform, workspace._command.Address,
                        workspace._command.Capacity, ref written, value))
                    return false;
                position++;
                if (value == '*')
                {
                    if (position >= sourceLength ||
                        !CopyByte(ref platform, workspace._command.Address,
                            workspace._command.Capacity, ref written,
                            platform.ReadUInt8(source, (int)position)))
                        return false;
                    position++;
                }
                continue;
            }

            if (!PutSeparator(ref platform, workspace._command.Address,
                    workspace._command.Capacity, ref written))
                return false;
            position += operatorLength;
            if (kind == RedirectionKind.ErrorToOutput)
            {
                if (parsed.Error.Path.IsNotNull || errorToOutput != 0) return false;
                errorToOutput = 1;
                continue;
            }
            while (position < sourceLength && IsWhitespace(
                    platform.ReadUInt8(source, (int)position)))
                position++;

            ref var target = ref parsed.Input;
            ref readonly var buffer = ref workspace._input;
            if (kind == RedirectionKind.Output)
            {
                target = ref parsed.Output;
                buffer = ref workspace._output;
            }
            else if (kind == RedirectionKind.Error)
            {
                if (errorToOutput != 0) return false;
                target = ref parsed.Error;
                buffer = ref workspace._error;
            }

            if (target.Path.IsNotNull || !ReadPath(ref platform, source, sourceLength,
                    ref position, buffer.Address, buffer.Capacity, out target.Length))
                return false;
            target.Path = buffer.Address;
            target.Append = append;
        }

        if (quote || !CopyByte(ref platform, workspace._command.Address,
                workspace._command.Capacity, ref written, 0))
            return false;
        commandLength = written - 1;
        spec.InputPath = parsed.Input.Path;
        spec.InputLength = parsed.Input.Length;
        spec.OutputPath = parsed.Output.Path;
        spec.OutputLength = parsed.Output.Length;
        spec.OutputAppend = parsed.Output.Append;
        spec.ErrorPath = parsed.Error.Path;
        spec.ErrorLength = parsed.Error.Length;
        spec.ErrorAppend = parsed.Error.Append;
        spec.ErrorToOutput = errorToOutput;
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ParsedTargets
    {
        internal ParsedTarget Input;
        internal ParsedTarget Output;
        internal ParsedTarget Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ParsedTarget
    {
        internal APTR Path;
        internal uint Length;
        internal uint Append;
    }

    private enum RedirectionKind : byte
    {
        None,
        Input,
        Output,
        Error,
        ErrorToOutput,
    }

    private static bool ReadPath<TPlatform>(
        ref TPlatform platform,
        APTR source,
        uint sourceLength,
        ref uint position,
        APTR destination,
        uint destinationCapacity,
        out uint pathLength)
        where TPlatform : struct, IAmigaGuestMemory
    {
        pathLength = 0;
        // Optional path buffers can be absent, even in a valid workspace.
        if (destination.IsNull)
            return false;
        var quote = false;
        while (position < sourceLength)
        {
            var value = platform.ReadUInt8(source, (int)position);
            if (!quote && (IsWhitespace(value) || value == ';'))
                break;
            position++;
            if (value == '"')
            {
                quote = !quote;
                continue;
            }
            if (value == '*')
            {
                if (position >= sourceLength)
                    return false;
                value = platform.ReadUInt8(source, (int)position++);
                var escaped = value | 0x20;
                if (escaped == 'e') value = 0x1B;
                else if (escaped == 'n') value = (byte)'\n';
                else if (escaped == 'r') value = (byte)'\r';
                else if (escaped == 't') value = (byte)'\t';
            }
            if (pathLength >= destinationCapacity - 1)
                return false;
            platform.WriteUInt8(destination, (int)pathLength++, value);
        }
        if (quote || pathLength == 0)
            return false;
        platform.WriteUInt8(destination, (int)pathLength, 0);
        return true;
    }

    private static bool PutSeparator<TPlatform>(
        ref TPlatform platform,
        APTR destination,
        uint capacity,
        ref uint written)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (written == 0 || IsWhitespace(platform.ReadUInt8(
                destination, (int)(written - 1))))
            return true;
        return CopyByte(ref platform, destination, capacity,
            ref written, (byte)' ');
    }

    private static bool CopyByte<TPlatform>(
        ref TPlatform platform,
        APTR destination,
        uint capacity,
        ref uint written,
        byte value)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (written >= capacity)
            return false;
        platform.WriteUInt8(destination, (int)written++, value);
        return true;
    }

    private static bool ValidSource<TPlatform>(
        ref TPlatform platform,
        APTR source,
        uint length)
        where TPlatform : struct, IAmigaGuestMemory =>
        length <= ShellTextParser.MaximumSourceLength &&
        (length == 0 || (!source.IsNull &&
            source.Raw <= uint.MaxValue - length &&
            platform.IsMapped(source, length)));

    private static bool ValidWorkspace<TPlatform>(
        ref TPlatform platform,
        in ShellRedirectionWorkspace workspace)
        where TPlatform : struct, IAmigaGuestMemory =>
        ValidBuffer(ref platform, workspace.Command,
            workspace.CommandCapacity) &&
        OptionalBuffer(ref platform, workspace.InputPath,
            workspace.InputCapacity) &&
        OptionalBuffer(ref platform, workspace.OutputPath,
            workspace.OutputCapacity) &&
        OptionalBuffer(ref platform, workspace.ErrorPath,
            workspace.ErrorCapacity);

    private static bool OptionalBuffer<TPlatform>(
        ref TPlatform platform,
        APTR address,
        uint capacity)
        where TPlatform : struct, IAmigaGuestMemory =>
        (address.IsNull && capacity == 0) ||
        ValidBuffer(ref platform, address, capacity);

    private static bool ValidBuffer<TPlatform>(
        ref TPlatform platform,
        APTR address,
        uint capacity)
        where TPlatform : struct, IAmigaGuestMemory =>
        !address.IsNull && capacity >= 2 &&
        address.Raw <= uint.MaxValue - capacity &&
        platform.IsMapped(address, capacity);

    private static bool IsWhitespace(byte value) =>
        value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';

    // Source and workspace ranges were checked before the overlap test.
    private static bool RangesOverlap(
        APTR source,
        uint length,
        APTR buffer,
        uint capacity) =>
        capacity != 0 && source.Raw < buffer.Raw + capacity &&
        buffer.Raw < source.Raw + length;
}

/// <summary>Applies and rolls back command-scoped redirection handles.</summary>
public static class ShellRedirectionTransaction
{
    public static bool TryOpen<TPlatform>(
        ref TPlatform platform,
        in ShellScriptFrameState frame,
        in ShellRedirectionSpec spec,
        out ShellRedirectionHandles handles)
        where TPlatform : struct, IShellPlatform, IShellScriptPlatform =>
        TryOpen(ref platform, in frame, frame.Output, in spec, out handles);

    internal static bool TryOpen<TPlatform>(
        ref TPlatform platform,
        in ShellScriptFrameState frame,
        BPTR output,
        in ShellRedirectionSpec spec,
        out ShellRedirectionHandles handles)
        where TPlatform : struct, IShellPlatform, IShellScriptPlatform
    {
        var cli = frame.Cli;
        var errorToOutput = spec.ErrorToOutput;
        var hasErrorPath = spec.HasErrorPath;
        handles.Input = frame.Input;
        handles.Output = output;
        handles.Error = frame.Error;
        handles.Owned = 0;
        if (errorToOutput > 1 || (errorToOutput != 0 && hasErrorPath))
            return false;
        if (spec.HasInput)
        {
            if (!platform.TryOpenScriptInput(cli, spec.InputPath, spec.InputLength,
                    out handles.Input) || handles.Input.IsNull)
                return false;
            handles.Owned |= 1;
        }
        if (spec.HasOutput)
        {
            if (!platform.TryOpenScriptOutput(cli, spec.OutputPath, spec.OutputLength,
                    spec.OutputAppend, out handles.Output) || handles.Output.IsNull)
            {
                Rollback(ref platform, cli, ref handles);
                return false;
            }
            handles.Owned |= 2;
        }
        if (hasErrorPath)
        {
            if (!platform.TryOpenScriptOutput(cli, spec.ErrorPath, spec.ErrorLength,
                    spec.ErrorAppend, out handles.Error) || handles.Error.IsNull)
            {
                Rollback(ref platform, cli, ref handles);
                return false;
            }
            handles.Owned |= 4;
        }
        if (errorToOutput != 0)
            handles.Error = handles.Output;
        return true;
    }

    public static bool Close<TPlatform>(
        ref TPlatform platform,
        in ShellScriptFrameState frame,
        ref ShellRedirectionHandles handles)
        where TPlatform : struct, IShellPlatform, IShellScriptPlatform =>
        Close(ref platform, frame.Cli, ref handles, out _, out _);

    /// <summary>Closes every owned handle while retaining the first close error.</summary>
    public static bool Close<TPlatform>(ref TPlatform platform,
        in ShellScriptFrameState frame, ref ShellRedirectionHandles handles,
        out ShellCommandDiagnostics failure, out bool failureCaptured)
        where TPlatform : struct, IShellPlatform, IShellScriptPlatform =>
        Close(ref platform, frame.Cli, ref handles, out failure, out failureCaptured);

    internal static bool Close<TPlatform>(ref TPlatform platform,
        APTR cli, ref ShellRedirectionHandles handles,
        out ShellCommandDiagnostics failure, out bool failureCaptured)
        where TPlatform : struct, IShellPlatform, IShellScriptPlatform
    {
        failure = default;
        failureCaptured = false;
        var success = true;
        if ((handles.Owned & 4) != 0)
            CloseOne(ref platform, cli, handles.Error,
                ref success, ref failure, ref failureCaptured);
        if ((handles.Owned & 2) != 0)
            CloseOne(ref platform, cli, handles.Output,
                ref success, ref failure, ref failureCaptured);
        if ((handles.Owned & 1) != 0)
            CloseOne(ref platform, cli, handles.Input,
                ref success, ref failure, ref failureCaptured);
        handles.Owned = 0;
        return success;
    }

    private static void CloseOne<TPlatform>(ref TPlatform platform, APTR cli,
        BPTR handle, ref bool success, ref ShellCommandDiagnostics failure,
        ref bool failureCaptured)
        where TPlatform : struct, IShellPlatform, IShellScriptPlatform
    {
        if (platform.TryCloseScriptRedirection(cli, handle)) return;
        if (success)
            failureCaptured = platform.TryCaptureCommandDiagnostics(cli,
                (int)ShellCommandResult.Error, out failure);
        success = false;
    }

    private static void Rollback<TPlatform>(ref TPlatform platform,
        APTR cli, ref ShellRedirectionHandles handles)
        where TPlatform : struct, IShellPlatform, IShellScriptPlatform
    {
        var captured = platform.TryCaptureCommandDiagnostics(cli,
            (int)ShellCommandResult.Error, out var openingFailure);
        Close(ref platform, cli, ref handles, out _, out _);
        if (captured)
            platform.TryPublishCommandDiagnostics(cli, in openingFailure);
    }
}

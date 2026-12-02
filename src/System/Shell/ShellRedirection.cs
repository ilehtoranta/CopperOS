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

    public APTR InputPath { get; set; }
    public uint InputLength { get; set; }
    public APTR OutputPath { get; set; }
    public uint OutputLength { get; set; }
    public uint OutputAppend { get; set; }
    public APTR ErrorPath { get; set; }
    public uint ErrorLength { get; set; }
    public uint ErrorAppend { get; set; }
    /// <summary>One when <c>*&lt;&gt;</c> routes errors to standard output.</summary>
    public uint ErrorToOutput { get; set; }

    public readonly bool HasInput => InputPath.IsNotNull && InputLength != 0;
    public readonly bool HasOutput => OutputPath.IsNotNull && OutputLength != 0;
    public readonly bool HasErrorPath => ErrorPath.IsNotNull && ErrorLength != 0;
    public readonly bool HasError => HasErrorPath || ErrorToOutput != 0;
    public readonly bool IsEmpty => !HasInput && !HasOutput && !HasError;
}

/// <summary>Caller-owned buffers used while parsing one command line.</summary>
public struct ShellRedirectionWorkspace
{
    internal APTR _command;
    internal uint _commandCapacity;
    internal APTR _inputPath;
    internal uint _inputCapacity;
    internal APTR _outputPath;
    internal uint _outputCapacity;
    internal APTR _errorPath;
    internal uint _errorCapacity;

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

    public APTR Command { readonly get => _command; set => _command = value; }
    public uint CommandCapacity { readonly get => _commandCapacity; set => _commandCapacity = value; }
    public APTR InputPath { readonly get => _inputPath; set => _inputPath = value; }
    public uint InputCapacity { readonly get => _inputCapacity; set => _inputCapacity = value; }
    public APTR OutputPath { readonly get => _outputPath; set => _outputPath = value; }
    public uint OutputCapacity { readonly get => _outputCapacity; set => _outputCapacity = value; }
    public APTR ErrorPath { readonly get => _errorPath; set => _errorPath = value; }
    public uint ErrorCapacity { readonly get => _errorCapacity; set => _errorCapacity = value; }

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
             (RangesOverlap(source, sourceLength, workspace.Command,
                     workspace.CommandCapacity) ||
              RangesOverlap(source, sourceLength, workspace.InputPath,
                     workspace.InputCapacity) ||
              RangesOverlap(source, sourceLength, workspace.OutputPath,
                     workspace.OutputCapacity) ||
              RangesOverlap(source, sourceLength, workspace.ErrorPath,
                     workspace.ErrorCapacity))))
            return false;

        var input = APTR.Null;
        var output = APTR.Null;
        var error = APTR.Null;
        uint inputLength = 0;
        uint outputLength = 0;
        uint errorLength = 0;
        uint outputAppend = 0;
        uint errorAppend = 0;
        uint errorToOutput = 0;
        var errorRedirectSet = false;
        var quote = false;
        var position = 0u;
        var written = 0u;
        while (position < sourceLength)
        {
            var value = platform.ReadUInt8(source, (int)position);
            if (value == 0)
                return false;
            if (leadingOnly && position >= argumentOffset && !IsWhitespace(value))
            {
                var redirection = value == '<' || value == '>' ||
                    (value == '*' && position + 1 < sourceLength &&
                     (platform.ReadUInt8(source, (int)position + 1) == '>' ||
                      (position + 2 < sourceLength &&
                       platform.ReadUInt8(source, (int)position + 1) == '<' &&
                       platform.ReadUInt8(source, (int)position + 2) == '>')));
                if (!redirection)
                {
                    if (!CopyRaw(ref platform, source, sourceLength, ref position,
                            workspace.Command, workspace.CommandCapacity, ref written))
                        return false;
                    break;
                }
            }
            if (value == ';' && !quote)
            {
                if (!CopyRaw(ref platform, source, sourceLength,
                        ref position, workspace.Command,
                        workspace.CommandCapacity, ref written))
                    return false;
                break;
            }
            if (value == '"')
            {
                quote = !quote;
                if (!CopyByte(ref platform, workspace.Command,
                        workspace.CommandCapacity, ref written, value))
                    return false;
                position++;
                continue;
            }
            var kind = RedirectionKind.None;
            uint operatorLength = 0;
            uint append = 0;
            var atOperatorBoundary = position == 0 || IsWhitespace(
                platform.ReadUInt8(source, (int)(position - 1)));
            if (!quote && atOperatorBoundary && value == '<')
            {
                kind = RedirectionKind.Input;
                operatorLength = 1;
            }
            else if (!quote && atOperatorBoundary && value == '>')
            {
                kind = RedirectionKind.Output;
                operatorLength = 1;
                if (position + 1 < sourceLength &&
                    platform.ReadUInt8(source, (int)(position + 1)) == '>')
                {
                    append = 1;
                    operatorLength = 2;
                }
            }
            else if (!quote && atOperatorBoundary && value == '*' &&
                position + 2 < sourceLength &&
                platform.ReadUInt8(source, (int)(position + 1)) == '<' &&
                platform.ReadUInt8(source, (int)(position + 2)) == '>')
            {
                kind = RedirectionKind.ErrorToOutput;
                operatorLength = 3;
            }
            else if (!quote && atOperatorBoundary && value == '*' &&
                position + 1 < sourceLength &&
                platform.ReadUInt8(source, (int)(position + 1)) == '>')
            {
                kind = RedirectionKind.Error;
                operatorLength = 2;
                if (position + 2 < sourceLength && platform.ReadUInt8(
                        source, (int)(position + 2)) == '>')
                {
                    append = 1;
                    operatorLength = 3;
                }
            }

            if (kind == RedirectionKind.None)
            {
                if (value == '*')
                {
                    if (!CopyByte(ref platform, workspace.Command,
                            workspace.CommandCapacity, ref written, value) ||
                        ++position >= sourceLength ||
                        !CopyByte(ref platform, workspace.Command,
                            workspace.CommandCapacity, ref written,
                            platform.ReadUInt8(source, (int)position)))
                        return false;
                    position++;
                    continue;
                }
                if (!CopyByte(ref platform, workspace.Command,
                        workspace.CommandCapacity, ref written, value))
                    return false;
                position++;
                continue;
            }

            if (!PutSeparator(ref platform, workspace.Command,
                    workspace.CommandCapacity, ref written))
                return false;
            position += operatorLength;
            if (kind == RedirectionKind.ErrorToOutput)
            {
                if (errorRedirectSet) return false;
                errorRedirectSet = true;
                errorToOutput = 1;
                continue;
            }
            while (position < sourceLength && IsWhitespace(
                    platform.ReadUInt8(source, (int)position)))
                position++;

            APTR path;
            uint pathCapacity;
            switch (kind)
            {
                case RedirectionKind.Input:
                    if (input.IsNotNull) return false;
                    path = workspace.InputPath;
                    pathCapacity = workspace.InputCapacity;
                    break;
                case RedirectionKind.Output:
                    if (output.IsNotNull) return false;
                    path = workspace.OutputPath;
                    pathCapacity = workspace.OutputCapacity;
                    break;
                case RedirectionKind.Error:
                    if (errorRedirectSet) return false;
                    errorRedirectSet = true;
                    path = workspace.ErrorPath;
                    pathCapacity = workspace.ErrorCapacity;
                    break;
                default:
                    return false;
            }

            if (!ReadPath(ref platform, source, sourceLength, ref position,
                    path, pathCapacity, out var pathLength))
                return false;
            switch (kind)
            {
                case RedirectionKind.Input:
                    input = path;
                    inputLength = pathLength;
                    break;
                case RedirectionKind.Output:
                    output = path;
                    outputLength = pathLength;
                    outputAppend = append;
                    break;
                default:
                    error = path;
                    errorLength = pathLength;
                    errorAppend = append;
                    break;
            }
        }

        if (quote || !CopyByte(ref platform, workspace.Command,
                workspace.CommandCapacity, ref written, 0))
            return false;
        commandLength = written - 1;
        spec = default;
        spec.InputPath = input;
        spec.InputLength = inputLength;
        spec.OutputPath = output;
        spec.OutputLength = outputLength;
        spec.OutputAppend = outputAppend;
        spec.ErrorPath = error;
        spec.ErrorLength = errorLength;
        spec.ErrorAppend = errorAppend;
        spec.ErrorToOutput = errorToOutput;
        return true;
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
        if (destination.IsNull || destinationCapacity < 2 ||
            destination.Raw > uint.MaxValue - destinationCapacity ||
            !platform.IsMapped(destination, destinationCapacity) ||
            position >= sourceLength ||
            platform.ReadUInt8(source, (int)position) == ';')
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
                if (value == 'e' || value == 'E') value = 0x1B;
                else if (value == 'n' || value == 'N') value = (byte)'\n';
                else if (value == 'r' || value == 'R') value = (byte)'\r';
                else if (value == 't' || value == 'T') value = (byte)'\t';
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

    private static bool CopyRaw<TPlatform>(
        ref TPlatform platform,
        APTR source,
        uint sourceLength,
        ref uint position,
        APTR destination,
        uint destinationCapacity,
        ref uint written)
        where TPlatform : struct, IAmigaGuestMemory
    {
        while (position < sourceLength)
        {
            if (!CopyByte(ref platform, destination, destinationCapacity,
                    ref written, platform.ReadUInt8(source, (int)position++)))
                return false;
        }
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
        if (destination.IsNull || capacity == 0 || written >= capacity)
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

    private static bool RangesOverlap(
        APTR first,
        uint firstLength,
        APTR second,
        uint secondLength)
    {
        if (firstLength == 0 || secondLength == 0 ||
            first.IsNull || second.IsNull)
            return false;
        if (first.Raw > uint.MaxValue - firstLength ||
            second.Raw > uint.MaxValue - secondLength)
            return true;
        return first.Raw < second.Raw + secondLength &&
            second.Raw < first.Raw + firstLength;
    }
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

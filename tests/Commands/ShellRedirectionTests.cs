using Amiga;
using CopperOS.Shell;

namespace CopperOS.Commands.Tests;

public sealed class ShellRedirectionTests
{
    [Theory]
    [InlineData(">out Echo", " Echo")]
    [InlineData("Echo\t>out <in\t*>err", "Echo\t \t")]
    [InlineData("Echo * >out", "Echo * ")]
    [InlineData("Echo value>literal >out ; >comment", "Echo value>literal  ; >comment")]
    public void Parser_preserves_existing_separators_in_an_exact_fit_command(string text, string expected)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        var source = platform.Store.PutAt(16, text);
        var workspace = CreateWorkspace();
        workspace.CommandCapacity = (uint)expected.Length + 1;
        var end = (int)(workspace.Command.Raw + workspace.CommandCapacity);
        platform.Store.Memory[end - 1] = platform.Store.Memory[end] = 0xcc;

        Assert.True(ShellRedirectionParser.Parse(ref platform, source, (uint)text.Length,
            in workspace, out var spec, out var length));
        Assert.Equal(expected, platform.Store.ReadText(workspace.Command, length));
        Assert.Equal("out", platform.Store.ReadText(spec.OutputPath, spec.OutputLength));
        Assert.Equal((byte)0, platform.Store.Memory[end - 1]);
        Assert.Equal((byte)0xcc, platform.Store.Memory[end]);
    }

    [Fact]
    public void Parser_extracts_bounded_targets_and_removes_operators()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        const string sourceText = "Echo hello >out *>>err <input";
        APTR source = platform.Store.PutAt(16, sourceText);
        ShellRedirectionWorkspace workspace = new(
            new APTR(100), 128,
            new APTR(260), 6,
            new APTR(340), 4,
            new APTR(420), 4);

        Assert.True(ShellRedirectionParser.Parse(
            ref platform,
            source,
            (uint)sourceText.Length,
            in workspace,
            out var spec,
            out var commandLength));

        Assert.Equal("Echo hello   ", platform.Store.ReadText(
            workspace.Command, commandLength));
        Assert.Equal("input", platform.Store.ReadText(
            spec.InputPath, spec.InputLength));
        Assert.Equal("out", platform.Store.ReadText(
            spec.OutputPath, spec.OutputLength));
        Assert.Equal("err", platform.Store.ReadText(
            spec.ErrorPath, spec.ErrorLength));
        Assert.Equal((uint)0, spec.OutputAppend);
        Assert.Equal((uint)1, spec.ErrorAppend);
    }

    [Fact]
    public void Parser_returns_an_empty_spec_when_a_later_target_exceeds_its_buffer()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        const string text = "Echo <input >out *>error";
        var source = platform.Store.PutAt(16, text);
        var workspace = CreateWorkspace();
        workspace.ErrorCapacity = 3;
        var guard = (int)(workspace.ErrorPath.Raw + workspace.ErrorCapacity);
        platform.Store.Memory[guard] = 0xcc;

        Assert.False(ShellRedirectionParser.Parse(ref platform, source, (uint)text.Length,
            in workspace, out var spec, out var length));
        Assert.True(spec.IsEmpty);
        Assert.Equal(0u, length);
        Assert.Equal((byte)0xcc, platform.Store.Memory[guard]);
    }

    [Theory]
    [InlineData("Echo >*E*n*R*t*Q", "\u001b\n\r\tQ")]
    [InlineData("Echo >\";quoted\"", ";quoted")]
    [InlineData("Echo > ;comment", null)]
    [InlineData("Echo >", null)]
    public void Parser_handles_escaped_paths_and_missing_targets(string text, string? expected)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        var source = platform.Store.PutAt(16, text);
        var workspace = CreateWorkspace();
        Assert.Equal(expected is not null, ShellRedirectionParser.Parse(ref platform, source,
            (uint)text.Length, in workspace, out var spec, out _));
        if (expected is not null)
            Assert.Equal(expected, platform.Store.ReadText(spec.OutputPath, spec.OutputLength));
        else
            Assert.True(spec.IsEmpty);
    }

    [Fact]
    public void Parser_preserves_quoted_operators_and_rejects_duplicate_streams()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        const string quotedText = "Echo \"a>b\"";
        APTR source = platform.Store.PutAt(16, quotedText);
        ShellRedirectionWorkspace workspace = CreateWorkspace();

        Assert.True(ShellRedirectionParser.Parse(
            ref platform, source, (uint)quotedText.Length,
            in workspace, out var spec, out var commandLength));
        Assert.True(spec.IsEmpty);
        Assert.Equal(quotedText, platform.Store.ReadText(
            workspace.Command, commandLength));

        const string errorRedirectText = "Echo hello *>err";
        source = platform.Store.PutAt(16, errorRedirectText);
        Assert.True(ShellRedirectionParser.Parse(ref platform, source,
            (uint)errorRedirectText.Length, in workspace, out var errorSpec,
            out commandLength));
        Assert.Equal("err", platform.Store.ReadText(errorSpec.ErrorPath,
            errorSpec.ErrorLength));
        Assert.Equal((uint)0, errorSpec.ErrorAppend);

        const string mergeErrorText = "Echo hello >out *<>";
        source = platform.Store.PutAt(16, mergeErrorText);
        Assert.True(ShellRedirectionParser.Parse(ref platform, source,
            (uint)mergeErrorText.Length, in workspace, out var mergeSpec,
            out commandLength));
        Assert.Equal("out", platform.Store.ReadText(mergeSpec.OutputPath,
            mergeSpec.OutputLength));
        Assert.True(mergeSpec.ErrorPath.IsNull);
        Assert.Equal(1u, mergeSpec.ErrorToOutput);
        Assert.True(mergeSpec.HasError);

        const string duplicateErrorRoute = "Echo hello *<> *>err";
        source = platform.Store.PutAt(16, duplicateErrorRoute);
        Assert.False(ShellRedirectionParser.Parse(ref platform, source,
            (uint)duplicateErrorRoute.Length, in workspace, out _, out _));

        const string oldUnixErrorRedirect = "Echo hello 2>err";
        source = platform.Store.PutAt(16, oldUnixErrorRedirect);
        Assert.True(ShellRedirectionParser.Parse(ref platform, source,
            (uint)oldUnixErrorRedirect.Length, in workspace, out var literalSpec,
            out commandLength));
        Assert.True(literalSpec.IsEmpty);
        Assert.Equal(oldUnixErrorRedirect, platform.Store.ReadText(
            workspace.Command, commandLength));

        const string adjacentOperatorText = "Echo hello>err";
        source = platform.Store.PutAt(16, adjacentOperatorText);
        Assert.True(ShellRedirectionParser.Parse(ref platform, source,
            (uint)adjacentOperatorText.Length, in workspace, out var adjacentSpec,
            out commandLength));
        Assert.True(adjacentSpec.IsEmpty);
        Assert.Equal(adjacentOperatorText, platform.Store.ReadText(
            workspace.Command, commandLength));

        const string escapedQuoteText = "Echo \"a*\"b\"";
        source = platform.Store.PutAt(16, escapedQuoteText);
        Assert.True(ShellRedirectionParser.Parse(
            ref platform, source, (uint)escapedQuoteText.Length,
            in workspace, out _, out commandLength));
        Assert.Equal(escapedQuoteText, platform.Store.ReadText(
            workspace.Command, commandLength));

        const string duplicateText = "Echo >one >two";
        source = platform.Store.PutAt(16, duplicateText);
        Assert.False(ShellRedirectionParser.Parse(
            ref platform, source, (uint)duplicateText.Length,
            in workspace, out _, out _));

        ShellRedirectionWorkspace overlapping = new(
            new APTR(16), 128,
            new APTR(260), 64,
            new APTR(340), 64,
            new APTR(420), 64);
        Assert.False(ShellRedirectionParser.Parse(
            ref platform, source, (uint)duplicateText.Length,
            in overlapping, out _, out _));
    }

    [Theory]
    [InlineData("Echo ok ; >literal", 0u, false, "Echo ok ; >")]
    [InlineData("Run >NIL: C:Child >child-output", 3u, true, "Run  C:Chil")]
    public void Parser_copies_only_the_available_prefix_of_a_truncated_literal_remainder(
        string sourceText, uint argumentOffset, bool leadingOnly, string prefix)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR source = platform.Store.PutAt(16, sourceText);
        var workspace = CreateWorkspace();
        workspace.CommandCapacity = (uint)prefix.Length;
        var guardAddress = (int)(workspace.Command.Raw + workspace.CommandCapacity);
        platform.Store.Memory[guardAddress] = 0xcc;

        ShellRedirectionSpec spec;
        uint length;
        var parsed = leadingOnly
            ? ShellRedirectionParser.ParseRunLeading(ref platform, source, (uint)sourceText.Length,
                argumentOffset, in workspace, out spec, out length)
            : ShellRedirectionParser.Parse(ref platform, source, (uint)sourceText.Length,
                in workspace, out spec, out length);

        Assert.False(parsed);
        Assert.True(spec.IsEmpty);
        Assert.Equal(0u, length);
        Assert.Equal(prefix, platform.Store.ReadText(workspace.Command, (uint)prefix.Length));
        Assert.Equal((byte)0xcc, platform.Store.Memory[guardAddress]);
    }

    [Fact]
    public void Transaction_rolls_back_already_opened_streams_on_failure()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.RedirectionOutputFailure = true;
        APTR inputPath = platform.Store.PutAt(32, "in");
        APTR outputPath = platform.Store.PutAt(48, "out");
        ShellRedirectionSpec spec = new(
            inputPath, 2,
            outputPath, 3, 0,
            APTR.Null, 0, 0);
        ShellScriptFrameState frame = new()
        {
            Cli = new APTR(8),
            Input = new BPTR(1),
            Output = new BPTR(1),
            Error = new BPTR(1),
        };

        Assert.False(ShellRedirectionTransaction.TryOpen(
            ref platform, in frame, in spec, out var handles));
        Assert.Equal(1, platform.Store.RedirectionOpenCount);
        Assert.Equal(1, platform.Store.RedirectionCloseCount);
        Assert.Equal((uint)0, handles.Owned);
    }

    [Fact]
    public void Error_to_output_shares_the_output_handle_without_double_ownership()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR outputPath = platform.Store.PutAt(48, "out");
        ShellRedirectionSpec spec = new(
            APTR.Null, 0,
            outputPath, 3, 0,
            APTR.Null, 0, 0)
        {
            ErrorToOutput = 1,
        };
        ShellScriptFrameState frame = new()
        {
            Cli = new APTR(8),
            Input = new BPTR(1),
            Output = new BPTR(2),
            Error = new BPTR(3),
        };

        Assert.True(ShellRedirectionTransaction.TryOpen(
            ref platform, in frame, in spec, out var handles));
        Assert.Equal(handles.Output.Raw, handles.Error.Raw);
        Assert.Equal(2u, handles.Owned);
        Assert.True(ShellRedirectionTransaction.Close(
            ref platform, in frame, ref handles));
        Assert.Equal(1, platform.Store.RedirectionCloseCount);
    }

    [Fact]
    public void Step_applies_output_redirection_only_for_the_current_command()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo hello >out\n";
        APTR frame = InitializeFrame(ref platform);
        ShellCommandWorkspace command = new(
            new APTR(400), 96,
            new APTR(520), 96,
            new APTR(640), 96,
            new APTR(760), 96,
            new APTR(880), 96,
            new APTR(1000), 96);
        ShellRedirectionWorkspace redirection = new(
            new APTR(1600), 256,
            new APTR(1900), 64,
            new APTR(2000), 64,
            new APTR(2100), 64);
        ShellScriptStepWorkspace workspace = new(
            new APTR(1100), 256,
            new APTR(1400), 64,
            in command,
            in redirection);

        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace,
                out var result));
        Assert.Equal(ShellInternalCommand.Echo, result.Command);
        Assert.Equal("out", platform.Store.RedirectionOutputPath);
        Assert.Equal(1, platform.Store.RedirectionOpenCount);
        Assert.Equal(1, platform.Store.RedirectionCloseCount);
        Assert.Equal("hello\n", platform.Store.OutputText);
    }

    [Fact]
    public void Step_passes_inherited_and_temporary_streams_to_external_commands()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "external >out\n";
        APTR frame = InitializeFrame(ref platform);
        ShellCommandWorkspace command = new(
            new APTR(400), 96,
            new APTR(520), 96,
            new APTR(640), 96,
            new APTR(760), 96,
            new APTR(880), 96,
            new APTR(1000), 96);
        ShellRedirectionWorkspace redirection = new(
            new APTR(1600), 256,
            new APTR(1900), 64,
            new APTR(2000), 64,
            new APTR(2100), 64);
        ShellScriptStepWorkspace workspace = new(
            new APTR(1100), 256,
            new APTR(1400), 64,
            in command,
            in redirection);

        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace,
                out var result));
        Assert.Equal(ShellInternalCommand.Unknown, result.Command);
        Assert.Equal("external ", platform.Store.LastScriptExternalCommand);
        Assert.Equal((uint)1, platform.Store.LastScriptInput.Raw);
        Assert.Equal((uint)21, platform.Store.LastScriptOutput.Raw);
        Assert.Equal((uint)1, platform.Store.LastScriptError.Raw);
        Assert.Equal(1, platform.Store.RedirectionCloseCount);
    }

    private static ShellRedirectionWorkspace CreateWorkspace() =>
        new(
            new APTR(100), 128,
            new APTR(260), 64,
            new APTR(340), 64,
            new APTR(420), 64);

    private static APTR InitializeFrame(
        ref EchoCommandTests.TestShellPlatform platform)
    {
        APTR frame = new(3000);
        ShellScriptFrameState state = new()
        {
            Cli = new APTR(8),
            Input = new BPTR(1),
            Output = new BPTR(1),
            Error = new BPTR(1),
            CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(
            ref platform, frame, in state));
        return frame;
    }
}

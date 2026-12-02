using Amiga;
using CopperOS.Shell;

namespace CopperOS.Commands.Tests;

public sealed class ShellScriptEngineTests
{
    [Fact]
    public void Backward_skip_resumes_after_the_matched_label_without_executing_it_again()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Lab target\nEcho reached\nSkip target BACK\n";
        platform.Store.ScanSkipSource = true;
        var frame = InitializeFrame(ref platform);
        Assert.True(platform.TryBindScriptFrame(new APTR(8), frame));
        var workspace = CreateWorkspace();
        Assert.Equal(ShellScriptStepStatus.Executed, ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed, ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed, ShellScriptEngine.Step(ref platform, frame, in workspace, out var jump));
        Assert.Equal(ShellInternalCommand.Skip, jump.Command);
        Assert.Equal(0, jump.CommandResult);
        Assert.Equal(ShellScriptStepStatus.Executed, ShellScriptEngine.Step(ref platform, frame, in workspace, out var resumed));
        Assert.Equal(ShellInternalCommand.Echo, resumed.Command);
        Assert.Equal("reached\nreached\n", platform.Store.OutputText);
        Assert.Equal(0, platform.Store.LabelDefineCount);
    }

    [Theory]
    [InlineData("Echo ordinary\n", false)]
    [InlineData(".KEY value\n", true)]
    [InlineData(".BRA {\nEcho ordinary\n", false)]
    public void Pre_scan_does_not_require_unused_numeric_storage(string script, bool expectedKey)
    {
        EchoCommandTests.TestShellPlatform platform = new(); platform.Store.ScriptText = script;
        var frame = InitializePreScanFrame(ref platform, APTR.Null, 0);
        var source = platform.Store.PutAt(7700, "S:scan"); var workspace = CreateWorkspace();
        var commandWorkspace = workspace.CommandWorkspace;
        commandWorkspace.ErrorCodes = APTR.Null; commandWorkspace.ErrorCodeCapacity = 0;
        workspace.CommandWorkspace = commandWorkspace;
        var result = ShellScriptPreScanner.Prepare(ref platform, new APTR(8), frame,
            new BPTR(1), source, 6, new APTR(7800), 64, in workspace, out var needed);
        Assert.NotEqual(ShellScriptPreScanResult.Failed, result); Assert.Equal(expectedKey, needed);
    }


    [Fact]
    public void Lazy_command_substitution_resumes_after_a_foreground_child()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo before`external`after\n";
        platform.Store.ScriptExternalPending = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        workspace.PromptTemplate = APTR.Null; workspace.PromptTemplateCapacity = 0;
        var waiting = ShellScriptEngine.Run(ref platform, frame, in workspace, 16);
        Assert.Equal(ShellScriptStepStatus.Waiting, waiting.Status);
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var suspended));
        Assert.Equal(1u, suspended.CurrentLine);
        Assert.Equal(ShellScriptDeferredCommandKind.CommandExpansion, suspended.DeferredCommand.Kind);
        platform.Store.ContinuationObservedState = ShellProcessContinuationState.Completed;
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 32);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal("beforeafter\n", platform.Store.OutputText);
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var completed));
        Assert.Equal(1, platform.Store.LazyPromptAllocations);
        Assert.True(completed.PendingCommand.IsNull);
        Assert.Equal(ShellScriptDeferredCommandKind.None, completed.DeferredCommand.Kind);
    }


    [Theory]
    [InlineData("Echo ordinary\n", "ordinary\n", 0)]
    [InlineData("Echo prefix`Echo value`suffix\n", "prefixvaluesuffix\n", 1)]
    [InlineData("Echo `Echo one`-`Echo two`\nEcho `Echo three`\n", "one-two\nthree\n", 1)]
    public void Noninteractive_prompt_storage_is_obtained_only_for_backticks(string script, string expected, int allocations)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = script;
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        workspace.PromptTemplate = APTR.Null; workspace.PromptTemplateCapacity = 0;
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 80);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal(expected, platform.Store.OutputText);
        Assert.Equal(allocations, platform.Store.LazyPromptAllocations);
    }

    [Fact]
    public void Failed_lazy_prompt_allocation_does_not_publish_expansion_state()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo `Echo value`\n";
        platform.Store.LazyPromptFailure = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        workspace.PromptTemplate = APTR.Null; workspace.PromptTemplateCapacity = 0;
        Assert.Equal(ShellScriptStepStatus.PlatformFailure,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var state));
        Assert.Equal(ShellScriptDeferredCommandKind.None, state.DeferredCommand.Kind);
        Assert.Equal(ShellScriptPromptExpansionPhase.None, state.PromptExpansion.Phase);
        Assert.Equal(0, platform.Store.LazyPromptAllocations);
    }

    [Fact]
    public void Indented_commands_resolve_aliases_from_the_first_command_token()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "  \tprobe hello\n";
        platform.Store.ScriptAliasReplacement = "Echo hello";
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("probe hello", platform.Store.LastScriptAliasSource);
        Assert.Equal("hello\n", platform.Store.OutputText);
    }

    [Theory]
    [InlineData("Echo $message", "hello disk\n")]
    [InlineData("Echo \"$message\"", "hello disk\n")]
    [InlineData("Echo ${message}suffix", "hello disksuffix\n")]
    [InlineData("Echo $global", "global value\n")]
    [InlineData("Echo $missing", "$missing\n")]
    [InlineData("Echo *$message", "$message\n")]
    [InlineData("Echo \"$message $message\"", "hello disk hello disk\n")]
    public void Reader_expands_environment_variables_before_dispatch(string text, string expected)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = text + "\n";
        platform.Store.LocalVariableName = "message";
        platform.Store.LocalVariableValue = "hello disk";
        platform.Store.GlobalVariableName = "global";
        platform.Store.GlobalVariableValue = "global value";
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal(expected, platform.Store.OutputText);
    }

    [Fact]
    public void Local_variable_wins_and_inserted_values_are_not_expanded_recursively()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo $message\n";
        platform.Store.LocalVariableName = "message";
        platform.Store.LocalVariableValue = "$message";
        platform.Store.GlobalVariableName = "message";
        platform.Store.GlobalVariableValue = "global";
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal("$message\n", platform.Store.OutputText);
    }

    [Theory]
    [InlineData("Quit 20")]
    [InlineData("EndCLI")]
    [InlineData("EndShell")]
    [InlineData("Skip target")]
    [InlineData("Skip BACK")]
    [InlineData("Lab target")]
    [InlineData("EndSkip")]
    public void Skipped_branch_does_not_terminate_the_reader(string command)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = command + "\nElse\nEcho continued\n";
        var frame = InitializeFrame(ref platform, ShellScriptFrameFlags.Active |
            ShellScriptFrameFlags.Skipping | ShellScriptFrameFlags.ConditionFalse);
        var workspace = CreateWorkspace();

        Assert.Equal(ShellScriptStepStatus.Skipped,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(0, platform.Store.ControlCount);
        Assert.Equal(0, platform.Store.SkipCount);
        Assert.Equal(0, platform.Store.LabelDefineCount);
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var state));
        Assert.Equal(0u, (uint)(state.Flags & (ShellScriptFrameFlags.EndRequested |
            ShellScriptFrameFlags.QuitRequested)));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var next));
        Assert.Equal(ShellInternalCommand.Else, next.Command);
    }

    [Theory]
    [InlineData(ShellControlAction.EndCli, false, 0)]
    [InlineData(ShellControlAction.EndCli, true, 0)]
    [InlineData(ShellControlAction.EndShell, false, 0)]
    [InlineData(ShellControlAction.EndShell, true, 0)]
    [InlineData(ShellControlAction.Quit, false, 5)]
    [InlineData(ShellControlAction.Quit, true, 5)]
    public void Recorded_exit_finishes_before_another_prompt_or_input_read(
        ShellControlAction action, bool interactive, int result)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        var flags = ShellScriptFrameFlags.Active |
            (interactive ? ShellScriptFrameFlags.Interactive : 0);
        var frame = InitializeFrame(ref platform, flags);
        Assert.True(ShellScriptFrameCodec.TryRecordControl(ref platform, frame,
            action, result));
        platform.Store.ScriptReadFailure = true;
        var workspace = CreateWorkspace();

        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);

        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal(result, run.Result);
        Assert.Equal(string.Empty, platform.Store.OutputText);
        Assert.Equal(0, platform.Store.ScriptSignalPollCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_command_is_not_launched_and_interactive_reader_recovers(bool interactive)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "missingcommand\nEcho recovery\n";
        platform.Store.ScriptLookupKind = ShellScriptLookupKind.NotFound;
        platform.Store.ScriptLookupPath = string.Empty;
        var flags = ShellScriptFrameFlags.Active |
            (interactive ? ShellScriptFrameFlags.Interactive : 0);
        var frame = InitializeFrame(ref platform, flags);
        var workspace = CreateWorkspace();
        Assert.Equal(interactive ? ShellScriptStepStatus.Executed : ShellScriptStepStatus.FailureLimitExceeded,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var missing));
        Assert.Equal((int)ShellCommandResult.Error, missing.CommandResult);
        Assert.Equal(0, platform.Store.ScriptExecuteCount);
        if (interactive)
        {
            var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);
            Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
            Assert.Contains("recovery\n", platform.Store.OutputText);
        }
    }

    [Fact]
    public void Missing_command_does_not_create_a_redirected_file_and_keeps_io_error()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "missingcommand >target\n";
        platform.Store.ScriptLookupKind = ShellScriptLookupKind.NotFound;
        platform.Store.ScriptLookupPath = string.Empty;
        var frame = InitializeFrame(ref platform, ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreatePromptWorkspace();
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var result));
        Assert.Equal((int)ShellCommandResult.Error, result.CommandResult);
        Assert.Equal(0, platform.Store.RedirectionOpenCount);
        Assert.Equal((int)DOS.Error.ObjectNotFound, platform.Store.PublishedDiagnostics.IoError);
    }

    [Theory]
    [InlineData("Stack invalid >out *>errors\n", "bad number\n", 22u, 2, 115)]
    [InlineData("missingcommand >unused *>errors\n", "missingcommand: Unknown command\n", 21u, 1, 205)]
    [InlineData("missingcommand >merged *<>\n", "missingcommand: Unknown command\n", 21u, 1, 205)]
    public void Shell_diagnostics_use_selected_error_stream_before_cleanup(string source,
        string message, uint errorHandle, int opens, int ioError)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = source;
        platform.Store.DistinctRedirectionHandles = true;
        platform.Store.ClobberIoErrorOnRedirectionOpen = true;
        if (source.StartsWith("missingcommand", StringComparison.Ordinal))
            platform.Store.ScriptLookupKind = ShellScriptLookupKind.NotFound;
        var frame = InitializeFrame(ref platform, ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreatePromptWorkspace();
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var step));
        Assert.Equal(10, step.CommandResult);
        Assert.Equal(message, platform.Store.StreamText(errorHandle));
        if (errorHandle == 22) Assert.Equal(string.Empty, platform.Store.StreamText(21));
        Assert.Equal(opens, platform.Store.RedirectionOpenCount);
        Assert.Equal(opens, platform.Store.RedirectionCloseCount);
        Assert.Equal(ioError, platform.Store.PublishedDiagnostics.IoError);
    }

    [Theory]
    [InlineData("Resident Missing >out\n", 21u)]
    [InlineData("Resident Missing >out *>errors\n", 22u)]
    [InlineData("Resident Missing >out *<>\n", 21u)]
    [InlineData("Resident >out *>errors\n", 21u)]
    [InlineData("Resident SYSTEM >out *>errors\n", 21u)]
    public void Resident_selects_diagnostics_separately_from_listing_output(string source,
        uint outputHandle)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = source;
        platform.Store.DistinctRedirectionHandles = true;
        var frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreatePromptWorkspace();
        var commandWorkspace = workspace.CommandWorkspace;
        commandWorkspace.Token = new APTR(6000);
        commandWorkspace.TokenCapacity = 256;
        workspace.CommandWorkspace = commandWorkspace;
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var step));
        Assert.Equal(0, step.CommandResult);
        Assert.Equal(1, platform.Store.ResidentCount);
        Assert.Equal(outputHandle, platform.Store.ResidentOutput.Raw);
        Assert.Equal(platform.Store.RedirectionOpenCount,
            platform.Store.RedirectionCloseCount);
    }

    [Theory]
    [InlineData("Resident one two three >out\n", 21u)]
    [InlineData("Resident one two three >out *>errors\n", 22u)]
    [InlineData("Resident one two three >out *<>\n", 21u)]
    public void Resident_ReadArgs_failure_reports_catalogue_error_before_closing_streams(
        string source, uint diagnosticHandle)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = source;
        platform.Store.DistinctRedirectionHandles = true;
        var frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreatePromptWorkspace();
        var commandWorkspace = workspace.CommandWorkspace;
        commandWorkspace.Token = new APTR(6000);
        commandWorkspace.TokenCapacity = 256;
        workspace.CommandWorkspace = commandWorkspace;
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var step));
        Assert.Equal(10, step.CommandResult);
        Assert.Equal(118, platform.Store.PublishedDiagnostics.IoError);
        Assert.Equal("wrong number of arguments\n", platform.Store.StreamText(diagnosticHandle));
        Assert.Equal(0, platform.Store.ResidentCount);
        Assert.Equal(platform.Store.RedirectionOpenCount,
            platform.Store.RedirectionCloseCount);
    }

    [Theory]
    [InlineData("SetEnv >out\n", 21u)]
    [InlineData("UnsetEnv >out\n", 21u)]
    [InlineData("SetEnv >out *>errors\n", 22u)]
    [InlineData("UnsetEnv >out *>errors\n", 22u)]
    [InlineData("SetEnv >out *<>\n", 21u)]
    [InlineData("UnsetEnv >out *<>\n", 21u)]
    public void Global_listing_receives_selected_builtin_diagnostic_stream(string source,
        uint diagnosticHandle)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = source;
        platform.Store.DistinctRedirectionHandles = true;
        var frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreatePromptWorkspace();
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var step));
        Assert.Equal(0, step.CommandResult);
        Assert.Equal(1, platform.Store.GlobalListCount);
        Assert.Equal(diagnosticHandle, platform.Store.GlobalListError.Raw);
        Assert.Equal(platform.Store.RedirectionOpenCount,
            platform.Store.RedirectionCloseCount);
    }

    [Fact]
    public void Missing_command_at_script_failure_limit_matches_original_v40_diagnostics()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "missingcommand\n";
        platform.Store.ScriptLookupKind = ShellScriptLookupKind.NotFound;
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        Assert.Equal(ShellScriptStepStatus.FailureLimitExceeded,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var step));
        Assert.Equal("missingcommand: Unknown command\nmissingcommand failed returncode 10\n",
            platform.Store.StreamText(1));
        Assert.Equal(10, step.CommandResult);
        Assert.Equal(205, platform.Store.PublishedDiagnostics.IoError);
    }

    [Fact]
    public void Diagnostic_write_failure_preserves_command_error_and_closes_redirections()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Stack invalid >out *>errors\n";
        platform.Store.ShortWrite = true;
        var frame = InitializeFrame(ref platform, ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreatePromptWorkspace();
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var step));
        Assert.Equal(10, step.CommandResult);
        Assert.Equal(115, platform.Store.PublishedDiagnostics.IoError);
        Assert.Equal(2, platform.Store.RedirectionCloseCount);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(int.MaxValue, "2147483647")]
    [InlineData(int.MinValue, "-2147483648")]
    public void Return_code_diagnostic_formats_full_signed_range(int result, string text)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        var name = platform.Store.PutAt(16, "test");
        Assert.True(ShellScriptDiagnostics.WriteReturnCode(ref platform, new BPTR(1), name, 4, result));
        Assert.Equal("test failed returncode " + text + "\n", platform.Store.OutputText);
    }

    [Fact]
    public void Interactive_run_recovers_after_malformed_redirection_and_quotes()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo >\nEcho recovered\nEcho \"unterminated\nEcho again\n";
        var frame = InitializeFrame(ref platform, ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreatePromptWorkspace();
        var result = ShellScriptEngine.Run(ref platform, frame, in workspace, 16);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, result.Status);
        Assert.Equal(0, result.Result);
        Assert.Equal("Syntax error\nrecovered\nSyntax error\nagain\n",
            platform.Store.OutputText.Replace("%N.%S> ", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void Script_run_continues_after_a_consumed_malformed_line_like_v40()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo >\nEcho after\n";
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        var result = ShellScriptEngine.Run(ref platform, frame, in workspace, 16);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, result.Status);
        Assert.Equal(0, result.Result);
        Assert.Equal("Syntax error\nafter\n", platform.Store.OutputText);
    }

    [Theory]
    [InlineData(ShellScriptStepStatus.EndOfFile, true)]
    [InlineData(ShellScriptStepStatus.FailureLimitExceeded, true)]
    [InlineData(ShellScriptStepStatus.Malformed, true)]
    [InlineData(ShellScriptStepStatus.Interrupted, true)]
    [InlineData(ShellScriptStepStatus.Terminated, true)]
    [InlineData(ShellScriptStepStatus.PlatformFailure, false)]
    [InlineData(ShellScriptStepStatus.InvalidFrame, false)]
    [InlineData(ShellScriptStepStatus.Waiting, false)]
    public void Ordinary_script_outcomes_are_distinct_from_runner_failures(ShellScriptStepStatus status, bool complete) =>
        Assert.Equal(complete, ShellScriptEngine.IsCompletedRunStatus(status));

    [Fact]
    public void Diagnostics_commit_buffered_fragments_in_command_order()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.BufferByteWrites = true;
        var name = platform.Store.PutAt(16, "missingcommand");
        var output = new BPTR(1);
        Assert.Equal(1, platform.WriteByte(output, (byte)'>'));
        Assert.True(ShellScriptDiagnostics.WriteMissingCommand(ref platform, output, name, 14));
        Assert.True(ShellScriptDiagnostics.WriteReturnCode(ref platform, output, name, 14, 10));
        Assert.True(ShellScriptDiagnostics.WriteDosError(ref platform, output, 115, new APTR(200), 64));
        Assert.Equal(">missingcommand: Unknown command\nmissingcommand failed returncode 10\nbad number\n",
            platform.Store.OutputText);
    }

    [Theory]
    [InlineData("Run Echo child >target\n", "Echo child >target")]
    [InlineData("Run Echo \"hello there\" >>target\n", "Echo \"hello there\" >>target")]
    [InlineData("Run Echo \"hello*Nworld\" >target\n", "Echo \"hello*Nworld\" >target")]
    [InlineData("Run Demo <input *>errors\n", "Demo <input *>errors")]
    public void Run_passes_redirection_to_the_background_command_without_opening_it(
        string line, string expectedCommand)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = line;
        var frame = InitializeFrame(ref platform);
        var workspace = CreateDiagnosticWorkspace();

        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var result));
        Assert.Equal((int)ShellCommandResult.Ok, result.CommandResult);
        Assert.Equal(expectedCommand, platform.Store.RunCommand);
        Assert.Equal(0, platform.Store.RedirectionOpenCount);
        Assert.Equal(0, platform.Store.RedirectionCloseCount);
    }

    [Fact]
    public void Run_keeps_parent_redirection_for_the_legacy_direct_executable_launcher()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.LegacyRunRedirection = true;
        platform.Store.ScriptText = "Run Echo child >target\n";
        var frame = InitializeFrame(ref platform);
        var workspace = CreateDiagnosticWorkspace();

        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var result));
        Assert.Equal((int)ShellCommandResult.Ok, result.CommandResult);
        Assert.Equal("Echo child", platform.Store.RunCommand.TrimEnd());
        Assert.Equal(1, platform.Store.RedirectionOpenCount);
        Assert.Equal(1, platform.Store.RedirectionCloseCount);
    }

    [Theory]
    [InlineData("Run >launcher Echo child >child\n", "Echo child >child", 2u, 1)]
    [InlineData("Run >\"launch file\" Echo \"a*b\" >\"child file\"\n", "Echo \"a*b\" >\"child file\"", 2u, 1)]
    [InlineData("Run <input >launcher *>errors Echo child >>child\n", "Echo child >>child", 7u, 3)]
    [InlineData("Run >launcher *<> Echo child *>errors\n", "Echo child *>errors", 2u, 1)]
    [InlineData("\"rU\" >launcher Echo child >child\n", "Echo child >child", 2u, 1)]
    [InlineData("R*uN >launcher Echo child >child\n", "Echo child >child", 2u, 1)]
    public void Run_transfers_leading_redirections_and_preserves_child_redirections(
        string line, string child, uint owned, int opens)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = line;
        var frame = InitializeFrame(ref platform);
        var workspace = CreateDiagnosticWorkspace();
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var result));
        Assert.Equal((int)ShellCommandResult.Ok, result.CommandResult);
        Assert.Equal(child, platform.Store.RunCommand.Trim());
        Assert.Equal(owned, platform.Store.RunOwnedStreams);
        Assert.Equal(opens, platform.Store.RedirectionOpenCount);
        Assert.Equal(0, platform.Store.RedirectionCloseCount);
    }

    [Fact]
    public void Run_accepts_whitespace_added_by_alias_expansion()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "background\n";
        platform.Store.ScriptAliasReplacement = " \trU >launcher Echo child >child";
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();

        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var result));
        Assert.Equal(ShellInternalCommand.Run, result.Command);
        Assert.Equal("Echo child >child", platform.Store.RunCommand.Trim());
        Assert.Equal(1, platform.Store.RedirectionOpenCount);
    }

    [Fact]
    public void Disabled_run_leaves_redirection_with_the_external_lookup()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Run Echo child >target\n";
        platform.Store.ScriptLookupKind = ShellScriptLookupKind.Resident;
        var frame = InitializeFrame(ref platform);
        var workspace = CreateDiagnosticWorkspace();
        Assert.True(platform.TrySetInternalCommandEnabled(new APTR(8), (uint)ShellInternalCommand.Run, 0));

        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var result));
        Assert.Equal(ShellInternalCommand.Unknown, result.Command);
        Assert.Equal("Run", platform.Store.LastScriptLookupName);
        Assert.Equal(1, platform.Store.RedirectionOpenCount);
        Assert.Equal(1, platform.Store.RedirectionCloseCount);
    }

    [Fact]
    public void Run_closes_leading_redirections_if_child_creation_fails()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Run >launcher Echo child\n";
        platform.Store.RunFailure = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreateDiagnosticWorkspace();
        _ = ShellScriptEngine.Step(ref platform, frame, in workspace, out _);
        Assert.Equal(1, platform.Store.RedirectionOpenCount);
        Assert.Equal(1, platform.Store.RedirectionCloseCount);
    }

    [Fact]
    public void Interactive_reader_continues_after_synchronous_command_error()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Stack bad\nEcho recovery\n";
        var frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreateWorkspace();
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var failed));
        Assert.Equal((int)ShellCommandResult.Error, failed.CommandResult);
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Contains("recovery\n", platform.Store.OutputText);
    }

    [Fact]
    public void Interactive_reader_continues_after_asynchronous_child_error()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "external\nEcho recovery\n";
        platform.Store.ScriptExternalPending = true;
        platform.Store.ContinuationResult = (int)ShellCommandResult.Error;
        var frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreateWorkspace();
        Assert.Equal(ShellScriptStepStatus.Waiting,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        platform.Store.ContinuationObservedState = ShellProcessContinuationState.Completed;
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var failed));
        Assert.Equal((int)ShellCommandResult.Error, failed.CommandResult);
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Contains("recovery\n", platform.Store.OutputText);
    }

    [Fact]
    public void Interactive_prompt_is_preflighted_then_emitted_as_literal_segments()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptPromptText = "CopperOS> ";
        var frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreateWorkspace();

        var status = ShellScriptEngine.Step(ref platform, frame,
            in workspace, out _);

        Assert.Equal(ShellScriptStepStatus.EndOfFile, status);
        Assert.Equal("CopperOS> ", platform.Store.OutputText);
        Assert.Equal(0, platform.Store.PromptWriteCount);
    }

    [Fact]
    public void Interactive_prompt_with_unmatched_backtick_emits_no_partial_prefix()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptPromptText = "prefix `Echo value suffix";
        var frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreateWorkspace();

        var status = ShellScriptEngine.Step(ref platform, frame,
            in workspace, out _);

        Assert.Equal(ShellScriptStepStatus.PlatformFailure, status);
        Assert.Equal(string.Empty, platform.Store.OutputText);
        Assert.Equal(1, platform.Store.PromptWriteCount);
    }

	[Fact]
	public void Interactive_prompt_executes_backtick_command_and_captures_its_output()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptPromptText = "prefix `Echo value` suffix";
		var frame = InitializeFrame(ref platform,
			ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
		var workspace = CreatePromptWorkspace();

		var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);

		Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
		Assert.Equal("prefix value\n suffix", platform.Store.OutputText);
		Assert.Equal(0, platform.Store.PromptWriteCount);
		Assert.Equal(1, platform.Store.ScriptDeleteCount);
	}

    [Theory]
    [InlineData("external", 21u, 2)]
    [InlineData("external >out", 22u, 3)]
    public void Prompt_substitution_uses_capture_output_unless_explicitly_redirected(
        string command, uint output, int streamCount)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.DistinctRedirectionHandles = true;
        platform.Store.ScriptPromptText = $"prefix `{command}` suffix";
        var frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
        var workspace = CreatePromptWorkspace();

        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 12);

        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal("prefix  suffix", platform.Store.OutputText);
        Assert.Equal(1u, platform.Store.LastScriptInput.Raw);
        Assert.Equal(output, platform.Store.LastScriptOutput.Raw);
        Assert.Equal(1u, platform.Store.LastScriptError.Raw);
        Assert.Equal(streamCount, platform.Store.RedirectionOpenCount);
        Assert.Equal(streamCount, platform.Store.RedirectionCloseCount);
        Assert.Equal(1, platform.Store.ScriptDeleteCount);
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var state));
        Assert.Equal(1u, state.Output.Raw);
    }

    [Theory]
    [InlineData("Echo prefix`Echo value`suffix\n", "prefixvaluesuffix\n")]
    [InlineData("Echo \"`Echo 2500000`\"\n", "2500000\n")]
    [InlineData("Echo \"before;`Echo value`;after\"\n", "before;value;after\n")]
    [InlineData("Echo left && Echo `Echo right`\n", "left\nright\n")]
    [InlineData("Echo `Echo one`-`Echo two`\n", "one-two\n")]
    [InlineData("Echo before`Echo NOLINE`after\n", "beforeafter\n")]
    [InlineData("Echo *`literal*`\n", "`literal`\n")]
    [InlineData("Echo `Echo value` ; `external`\n", "value\n")]
    [InlineData("`Echo NOLINE`\nEcho complete\n", "complete\n")]
    public void Script_command_substitution_captures_output_before_parsing_arguments(string script, string expected)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = script;
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 48);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal(expected, platform.Store.OutputText);
    }

    [Fact]
    public void Command_substitution_uses_the_line_capacity_instead_of_the_prompt_limit()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = new string(' ', 300) + "Echo `Echo value`\n";
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        workspace.Line = new APTR(6000);
        workspace.LineCapacity = 1024;
        workspace.PromptTemplate = new APTR(7100);
        workspace.PromptTemplateCapacity = 1028;
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 32);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal("value\n", platform.Store.OutputText);
    }

    [Fact]
    public void Script_command_substitution_resumes_after_a_foreground_child()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo before`external`after\n";
        platform.Store.ScriptExternalPending = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        var waiting = ShellScriptEngine.Run(ref platform, frame, in workspace, 16);
        Assert.Equal(ShellScriptStepStatus.Waiting, waiting.Status);
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var suspended));
        Assert.Equal(1u, suspended.CurrentLine);
        Assert.Equal(ShellScriptDeferredCommandKind.CommandExpansion, suspended.DeferredCommand.Kind);
        platform.Store.ContinuationObservedState = ShellProcessContinuationState.Completed;
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 32);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal("beforeafter\n", platform.Store.OutputText);
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var completed));
        Assert.True(completed.PendingCommand.IsNull);
        Assert.Equal(ShellScriptDeferredCommandKind.None, completed.DeferredCommand.Kind);
    }

    [Fact]
    public void Command_substitution_continues_at_an_embedded_nul_on_the_next_capture_read()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo \"left  `external`right\"\n";
        platform.Store.ScriptExternalPending = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();

        Assert.Equal(ShellScriptStepStatus.Waiting,
            ShellScriptEngine.Run(ref platform, frame, in workspace, 16).Status);
        var capture = platform.Store.PromptCapture;
        capture.AddRange("alpha\0"u8.ToArray());
        while (capture.Count < workspace.CommandWorkspace.TokenCapacity)
            capture.Add((byte)'X');
        capture.AddRange("omega\n"u8.ToArray());
        platform.Store.ContinuationObservedState = ShellProcessContinuationState.Completed;

        Assert.Equal(ShellScriptStepStatus.EndOfFile,
            ShellScriptEngine.Run(ref platform, frame, in workspace, 32).Status);
        Assert.Equal("left  alphaomegaright\n", platform.Store.OutputText);
    }

    [Theory]
    [InlineData("Echo `external` `unterminated\n")]
    [InlineData("Echo left && Echo `unterminated\n")]
    public void Unmatched_backtick_prevents_an_earlier_command_from_running(string script)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = script;
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();

        Assert.Equal(ShellScriptStepStatus.PlatformFailure,
            ShellScriptEngine.Run(ref platform, frame, in workspace, 16).Status);
        Assert.Equal(0, platform.Store.ScriptExecuteCount);
        Assert.Equal(string.Empty, platform.Store.OutputText);
    }

    [Fact]
    public void Failed_command_capture_cannot_return_a_successful_script_result()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo `Echo value`\n";
        platform.Store.RedirectionOutputFailure = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreatePromptWorkspace();
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 16);
        Assert.Equal(ShellScriptStepStatus.PlatformFailure, run.Status);
        Assert.Equal((int)ShellCommandResult.Error, run.Result);
    }

    [Theory]
    [InlineData("Echo `external`\n")]
    [InlineData("If \"`external`\" GE \"1\" VAL\n")]
    public void Skipped_branches_do_not_run_command_substitutions(string script)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = script;
        var frame = InitializeFrame(ref platform, ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Skipping);
        var workspace = CreatePromptWorkspace();
        Assert.Equal(ShellScriptStepStatus.Skipped, ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(0, platform.Store.ScriptExecuteCount);
        Assert.Equal(string.Empty, platform.Store.OutputText);
    }

	[Fact]
	public void Interactive_prompt_continues_after_malformed_backtick_command()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptPromptText = "prefix `Echo \"unterminated` suffix";
		var frame = InitializeFrame(ref platform,
			ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Interactive);
		var workspace = CreatePromptWorkspace();

		var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);

		Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
		Assert.Equal("prefix  suffix", platform.Store.OutputText);
		Assert.Equal(0, platform.Store.PromptWriteCount);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var frameState));
		Assert.Equal((int)ShellCommandResult.Error, frameState.LastResult);
	}

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Final_async_error_survives_EOF_and_runner_cleanup_before_Shell_child_exit(bool completesDuringLaunch)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "external\n; trailing comment\n\n";
        platform.Store.ScriptExternalPending = true;
        platform.Store.ScriptChildCompletesDuringLaunch = completesDuringLaunch;
        platform.Store.ContinuationResult = (int)ShellCommandResult.Warn;
        platform.Store.ContinuationIoError = (int)DOS.Error.ObjectNotFound;
        platform.Store.ContinuationReleaseClearsRecord = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreateWorkspace();
        Assert.Equal(ShellScriptStepStatus.Waiting,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        platform.Store.ContinuationObservedState = ShellProcessContinuationState.Completed;
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal((int)ShellCommandResult.Warn, run.Result);
        Assert.Equal(0, platform.Store.CommandIoError);
        Assert.Equal((int)DOS.Error.ObjectNotFound, platform.Store.PublishedDiagnostics.IoError);

        Assert.True(ShellScriptCompletionDiagnostics.TryCapture(ref platform,
            new APTR(8), in run, out var captured));
        // Model runner close/free/unbind operations clearing the current error.
        platform.Store.CommandIoError = (int)DOS.Error.DiskFull;
        Assert.True(platform.TryBeginCommandDiagnostics(new APTR(8)));
        Assert.True(platform.TryPublishCommandDiagnostics(new APTR(8), in captured));
        Assert.True(platform.TryCaptureCommandDiagnostics(new APTR(8), run.Result,
            out var nativeExitSnapshot));
        Assert.Equal((int)ShellCommandResult.Warn, nativeExitSnapshot.ReturnCode);
        Assert.Equal((int)DOS.Error.ObjectNotFound, nativeExitSnapshot.IoError);
    }

    [Fact]
	public void Successful_why_reports_warn_and_preserves_previous_secondary_error()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Why\nWhy\n";
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();
		Assert.True(ShellScriptFrameCodec.TryRecordResult(ref platform, frame, 10));
		platform.Store.PublishedDiagnostics = new ShellCommandDiagnostics
			{ ReturnCode = 10, IoError = (int)DOS.Error.ObjectNotFound };
		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var state));
		Assert.Equal(5, state.LastResult);
		Assert.Equal(5, platform.Store.PublishedDiagnostics.ReturnCode);
		Assert.Equal((int)DOS.Error.ObjectNotFound, platform.Store.PublishedDiagnostics.IoError);
		Assert.Equal((int)DOS.Error.ObjectNotFound, platform.Store.LastWhyDiagnostics.IoError);
		Assert.Equal(2, platform.Store.WhyCount);
	}

    [Fact]
    public void Why_warn_result_reaches_a_failure_limit_of_five()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "FailAt 5\nWhy\nEcho must-not-run\n";
        var frame = InitializeFrame(ref platform);
        var workspace = CreateWorkspace();
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);
        Assert.Equal(ShellScriptStepStatus.FailureLimitExceeded, run.Status);
        Assert.Equal(5, run.Result);
        Assert.Equal(0, platform.Store.PublishedDiagnostics.IoError);
        Assert.DoesNotContain("must-not-run", platform.Store.OutputText);
    }

    [Fact]
	public void Failed_why_publishes_its_own_failure()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Why\n";
		platform.Store.WhyFailure = true;
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();
		Assert.True(ShellScriptFrameCodec.TryRecordResult(ref platform, frame, 5));
		platform.Store.PublishedDiagnostics = new ShellCommandDiagnostics
			{ ReturnCode = 5, IoError = (int)DOS.Error.ObjectNotFound };
		_ = ShellScriptEngine.Step(ref platform, frame, in workspace, out _);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var state));
		Assert.Equal((int)ShellCommandResult.Fail, state.LastResult);
		Assert.Equal((int)ShellCommandResult.Fail, platform.Store.PublishedDiagnostics.ReturnCode);
	}

    [Fact]
	public void Synchronous_ReadArgs_error_reaches_the_default_failure_limit()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Stack bad\nEcho must-not-run\n";
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();
		var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 4);
		Assert.Equal(ShellScriptStepStatus.FailureLimitExceeded, run.Status);
		Assert.Equal((int)ShellCommandResult.Error, run.Result);
		Assert.Equal(1u, run.Steps);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var frameState));
		Assert.Equal(2u, frameState.CurrentLine);
		Assert.Equal((int)DOS.Error.BadNumber, platform.Store.CommandIoError);
		Assert.True(ShellScriptCompletionDiagnostics.TryCapture(ref platform,
			new APTR(8), in run, out var captured));
        Assert.True(platform.TryBeginCommandDiagnostics(new APTR(8)));
        Assert.True(platform.TryPublishCommandDiagnostics(new APTR(8), in captured));
		Assert.Equal((int)DOS.Error.BadNumber, platform.Store.CommandIoError);
	}

	[Fact]
	public void Conditional_and_runs_the_right_command_before_advancing_the_script()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Echo alpha && Echo beta\n";
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();

		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var deferred));
		Assert.Equal(ShellScriptDeferredCommandKind.ConditionalAnd,
			deferred.DeferredCommand.Kind);
		Assert.Equal(1u, deferred.CurrentLine);

		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal("alpha\nbeta\n", platform.Store.OutputText);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var completed));
		Assert.Equal(ShellScriptDeferredCommandKind.None,
			completed.DeferredCommand.Kind);
		Assert.Equal(2u, completed.CurrentLine);
	}

	[Fact]
	public void Output_concatenation_runs_both_commands_on_the_inherited_stream()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Echo alpha || Echo beta\n";
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();

		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var deferred));
		Assert.Equal(ShellScriptDeferredCommandKind.OutputConcatenation,
			deferred.DeferredCommand.Kind);
		Assert.Equal(1u, deferred.CurrentLine);
		Assert.Equal("alpha\n", platform.Store.OutputText);

		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal("alpha\nbeta\n", platform.Store.OutputText);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var completed));
		Assert.Equal(ShellScriptDeferredCommandKind.None,
			completed.DeferredCommand.Kind);
		Assert.Equal(2u, completed.CurrentLine);
	}

	[Fact]
	public void Output_concatenation_runs_right_command_after_left_failure()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Stack invalid || Echo after\n";
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();

		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var deferred));
		Assert.Equal((int)ShellCommandResult.Error, deferred.LastResult);
		Assert.Equal(ShellScriptDeferredCommandKind.OutputConcatenation,
			deferred.DeferredCommand.Kind);

		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("bad number\nafter\n", platform.Store.OutputText);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var completed));
		Assert.Equal((int)ShellCommandResult.Ok, completed.LastResult);
		Assert.Equal(2u, completed.CurrentLine);
	}

	[Fact]
	public void Unimplemented_pipe_is_not_dispatched_as_arguments()
	{
		const string script = "Echo before | Echo after\n";
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = script;
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();

		var status = ShellScriptEngine.Step(ref platform, frame,
			in workspace, out var step);

		Assert.Equal(ShellScriptStepStatus.UnsupportedOperator, status);
		Assert.Equal(ShellInternalCommand.Unknown, step.Command);
		Assert.Equal((int)ShellCommandResult.Error, step.CommandResult);
		Assert.Equal(string.Empty, platform.Store.OutputText);
		Assert.Equal(0, platform.Store.ReadArgsAttemptCount);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var state));
		Assert.Equal(2u, state.CurrentLine);
		Assert.Equal((int)ShellCommandResult.Error, state.LastResult);
	}

	[Fact]
	public void Output_concatenation_waits_for_external_command_before_continuing()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "external || Echo after\n";
		platform.Store.ScriptExternalPending = true;
		platform.Store.ContinuationResult = 20;
		platform.Store.ContinuationReleaseClearsRecord = true;
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();

		Assert.Equal(ShellScriptStepStatus.Waiting,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var pending));
		Assert.Equal(ShellScriptDeferredCommandKind.OutputConcatenation,
			pending.DeferredCommand.Kind);

		platform.Store.ContinuationObservedState =
			ShellProcessContinuationState.Completed;
		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var resumed));
		Assert.Equal(1u, resumed.CurrentLine);
		Assert.Equal(ShellScriptDeferredCommandKind.OutputConcatenation,
			resumed.DeferredCommand.Kind);

		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal("after\n", platform.Store.OutputText);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var completed));
		Assert.Equal(2u, completed.CurrentLine);
	}

	[Theory]
	[InlineData(5, ShellScriptStepStatus.Executed, 1u, "after\n")]
	[InlineData(20, ShellScriptStepStatus.FailureLimitExceeded, 2u, "")]
	public void Conditional_and_waits_for_external_result_before_deciding(
		int childResult, ShellScriptStepStatus expectedStatus,
		uint expectedLine, string expectedOutput)
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "external && Echo after\n";
		platform.Store.ScriptExternalPending = true;
		platform.Store.ContinuationResult = childResult;
		platform.Store.ContinuationReleaseClearsRecord = true;
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();

		Assert.Equal(ShellScriptStepStatus.Waiting,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var pending));
		Assert.Equal(ShellScriptDeferredCommandKind.ConditionalAnd,
			pending.DeferredCommand.Kind);

		platform.Store.ContinuationObservedState =
			ShellProcessContinuationState.Completed;
		Assert.Equal(expectedStatus,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var completed));
		Assert.Equal(expectedLine, completed.CurrentLine);
		if (childResult < 10)
			Assert.Equal(ShellScriptStepStatus.Executed,
				ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal(expectedOutput, platform.Store.OutputText);
	}

	[Fact]
	public void Failat_raises_the_frame_limit_and_allows_an_error_below_it()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Failat 11\nStack bad\nEcho reached\n";
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();

		var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 5);

		Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
		Assert.Equal((int)ShellCommandResult.Ok, run.Result);
		Assert.Equal(11u, platform.Store.FailureLimit);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var frameState));
		Assert.Equal(11u, frameState.FailureLimit);
	}

    [Theory]
    [InlineData("")]
    [InlineData("; empty script\n\n")]
    [InlineData("Stack 4096\n")]
    public void Successful_script_exit_does_not_inherit_previous_CLI_error(string script)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = script;
        platform.Store.PublishedDiagnostics = new ShellCommandDiagnostics
        {
            ReturnCode = (int)ShellCommandResult.Error,
            IoError = (int)DOS.Error.BadNumber,
        };
        var frame = InitializeFrame(ref platform);
        var workspace = CreateWorkspace();
        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 5);
        Assert.Equal(ShellScriptStepStatus.EndOfFile, run.Status);
        Assert.Equal(0, run.Result);
        Assert.True(ShellScriptCompletionDiagnostics.TryCapture(ref platform,
            new APTR(8), in run, out var captured));
        Assert.Equal(0, captured.ReturnCode);
        Assert.Equal(0, captured.IoError);
    }

    [Fact]
    public void Non_EOF_failure_uses_fresh_error_before_cleanup_not_prior_CLI_result()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.CommandIoError = (int)DOS.Error.DiskFull;
        platform.Store.PublishedDiagnostics = new ShellCommandDiagnostics
        {
            ReturnCode = (int)ShellCommandResult.Error,
            IoError = (int)DOS.Error.BadNumber,
        };
        var run = new ShellScriptRunResult(ShellScriptStepStatus.PlatformFailure,
            (int)ShellCommandResult.Error, 1);
        Assert.True(ShellScriptCompletionDiagnostics.TryCapture(ref platform,
            new APTR(8), in run, out var captured));
        Assert.Equal((int)DOS.Error.DiskFull, captured.IoError);
        Assert.True(platform.TryBeginCommandDiagnostics(new APTR(8)));
        Assert.True(platform.TryPublishCommandDiagnostics(new APTR(8), in captured));
        Assert.Equal((int)DOS.Error.DiskFull, platform.Store.CommandIoError);
    }

    [Fact]
    public void EOF_result_mismatch_does_not_attach_an_unrelated_published_error()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.PublishedDiagnostics = new ShellCommandDiagnostics
        {
            ReturnCode = (int)ShellCommandResult.Error,
            IoError = (int)DOS.Error.BadNumber,
        };
        var run = new ShellScriptRunResult(ShellScriptStepStatus.EndOfFile,
            (int)ShellCommandResult.Warn, 1);
        Assert.True(ShellScriptCompletionDiagnostics.TryCapture(ref platform,
            new APTR(8), in run, out var captured));
        Assert.Equal((int)ShellCommandResult.Warn, captured.ReturnCode);
        Assert.Equal(0, captured.IoError);
    }

    [Fact]
    public void Pending_script_does_not_capture_a_final_process_outcome()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        var run = new ShellScriptRunResult(ShellScriptStepStatus.Waiting, 0, 1);
        Assert.False(ShellScriptCompletionDiagnostics.TryCapture(ref platform,
            new APTR(8), in run, out _));
    }

    [Fact]
    public void Child_already_completed_when_launch_returns_is_collected_on_next_step()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "external\nEcho after\n";
        platform.Store.ScriptExternalPending = true;
        platform.Store.ScriptChildCompletesDuringLaunch = true;
        platform.Store.ContinuationResult = 5;
        platform.Store.ContinuationIoError = (int)DOS.Error.ObjectNotFound;
        platform.Store.ContinuationReleaseClearsRecord = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreateWorkspace();
        Assert.Equal(ShellScriptStepStatus.Waiting,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var completed));
        Assert.Equal(5, completed.CommandResult);
        Assert.Equal(1, platform.Store.ContinuationReleaseCount);
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var current));
        Assert.True(current.PendingCommand.IsNull);
        Assert.Equal(5, current.LastResult);
        Assert.Equal(5, platform.Store.PublishedDiagnostics.ReturnCode);
        Assert.Equal((int)DOS.Error.ObjectNotFound,
            platform.Store.PublishedDiagnostics.IoError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Child_saved_secondary_error_reaches_Why_after_acknowledgement(bool completesDuringLaunch)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "external\nWhy\n";
        platform.Store.ScriptExternalPending = true;
        platform.Store.ScriptChildCompletesDuringLaunch = completesDuringLaunch;
        platform.Store.ScriptCommandIoError = (int)DOS.Error.BadNumber;
        platform.Store.ContinuationResult = (int)ShellCommandResult.Warn;
        platform.Store.ContinuationIoError = (int)DOS.Error.ObjectNotFound;
        platform.Store.ContinuationReleaseClearsRecord = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreateWorkspace();

        Assert.Equal(ShellScriptStepStatus.Waiting,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(0, platform.Store.DiagnosticsPublishCount);
        platform.Store.CommandIoError = (int)DOS.Error.DiskFull;
        platform.Store.ContinuationObservedState = ShellProcessContinuationState.Completed;
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal((int)DOS.Error.ObjectNotFound,
            platform.Store.PublishedDiagnostics.IoError);
        Assert.Equal((int)ShellCommandResult.Warn,
            platform.Store.PublishedDiagnostics.ReturnCode);
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal((int)DOS.Error.ObjectNotFound, platform.Store.LastWhyDiagnostics.IoError);
        Assert.Equal((int)ShellCommandResult.Warn, platform.Store.LastWhyDiagnostics.ReturnCode);
        Assert.Equal(1, platform.Store.ContinuationReleaseCount);
    }

    [Fact]
    public void Failed_child_diagnostics_read_does_not_acknowledge_or_advance()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "external\n";
        platform.Store.ScriptExternalPending = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreateWorkspace();
        Assert.Equal(ShellScriptStepStatus.Waiting,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        platform.Store.ContinuationObservedState = ShellProcessContinuationState.Completed;
        platform.Store.ContinuationDiagnosticsFailure = true;
        Assert.Equal(ShellScriptStepStatus.PlatformFailure,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(0, platform.Store.ContinuationReleaseCount);
        Assert.Equal(0, platform.Store.DiagnosticsPublishCount);
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var pending));
        Assert.True(pending.PendingCommand.IsNotNull);
        Assert.Equal(0u, pending.CurrentOffset);
        platform.Store.ContinuationDiagnosticsFailure = false;
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(1, platform.Store.ContinuationReleaseCount);
    }

    [Fact]
    public void Frame_registration_failure_does_not_invent_child_failure_after_publication()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "external\n";
        platform.Store.ScriptExternalPending = true;
        platform.Store.ScriptCorruptFrameAfterLaunch = true;
        var frame = InitializeFrame(ref platform);
        var workspace = CreateWorkspace();
        Assert.Equal(ShellScriptStepStatus.PlatformFailure,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.True(ShellProcessContinuationCodec.TryRead(ref platform,
            platform.Store.ScriptExternalContinuation, out var child));
        Assert.Equal(ShellProcessContinuationState.Running, child.State);
        Assert.Equal(0, platform.Store.ContinuationReleaseCount);
    }

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Failed_command_diagnostics_reach_Why_after_redirection_cleanup(bool redirect)
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = redirect ? "Stack bad >out\nWhy\n" :
			"Stack bad\nWhy\n";
		platform.Store.FailureLimit = 11;
		var frame = InitializeFrame(ref platform);
		var workspace = CreateDiagnosticWorkspace();

		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out var failed));
		Assert.Equal((int)ShellCommandResult.Error, failed.CommandResult);
		Assert.Equal((int)DOS.Error.BadNumber, platform.Store.PublishedDiagnostics.IoError);
		Assert.Equal((int)ShellCommandResult.Error,
			platform.Store.PublishedDiagnostics.ReturnCode);
		Assert.Equal(redirect ? 1 : 0, platform.Store.RedirectionCloseCount);
		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal((int)DOS.Error.BadNumber, platform.Store.LastWhyDiagnostics.IoError);
		Assert.Equal((int)ShellCommandResult.Error, platform.Store.LastWhyDiagnostics.ReturnCode);
	}

	[Fact]
	public void Successful_command_clears_stale_error_in_published_diagnostics()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Stack 4096\n";
		platform.Store.CommandIoError = (int)DOS.Error.ObjectNotFound;
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();

		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out var result));
		Assert.Equal((int)ShellCommandResult.Ok, result.CommandResult);
		Assert.Equal(0, platform.Store.PublishedDiagnostics.ReturnCode);
		Assert.Equal(0, platform.Store.PublishedDiagnostics.IoError);
		Assert.Equal(0, platform.Store.CommandIoError);
	}

	[Fact]
	public void First_cleanup_failure_survives_later_successful_closes()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Echo hello <in >out *>err\nWhy\n";
		platform.Store.FailureLimit = 11;
		platform.Store.RedirectionCloseFailAt = 1;
		var frame = InitializeFrame(ref platform);
		var workspace = CreateDiagnosticWorkspace();

		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out var result));
		Assert.Equal(3, platform.Store.RedirectionCloseCount);
		Assert.Equal((int)ShellCommandResult.Error, result.CommandResult);
		Assert.Equal((int)DOS.Error.DiskFull, platform.Store.PublishedDiagnostics.IoError);
		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal((int)DOS.Error.DiskFull, platform.Store.LastWhyDiagnostics.IoError);
	}

	[Fact]
	public void Pending_child_does_not_publish_its_parents_diagnostic_state()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "external\n";
		platform.Store.ScriptExternalPending = true;
		platform.Store.ScriptCommandIoError = (int)DOS.Error.DiskFull;
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();

		Assert.Equal(ShellScriptStepStatus.Waiting,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal(0, platform.Store.DiagnosticsPublishCount);
		platform.Store.ContinuationObservedState = ShellProcessContinuationState.Completed;
		platform.Store.ContinuationResult = (int)ShellCommandResult.Error;
		Assert.Equal(ShellScriptStepStatus.FailureLimitExceeded,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal(1, platform.Store.DiagnosticsPublishCount);
		Assert.Equal(0, platform.Store.PublishedDiagnostics.IoError);
	}

	[Fact]
	public void Nonzero_result_without_a_fresh_error_does_not_reuse_previous_failure()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Stack bad\nStack 0\n";
		platform.Store.FailureLimit = 11;
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();
		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal((int)DOS.Error.BadNumber, platform.Store.PublishedDiagnostics.IoError);
		Assert.Equal(ShellScriptStepStatus.Executed,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out var invalidStack));
		Assert.Equal((int)ShellCommandResult.Error, invalidStack.CommandResult);
		Assert.Equal((int)ShellCommandResult.Error, platform.Store.PublishedDiagnostics.ReturnCode);
		Assert.Equal(0, platform.Store.PublishedDiagnostics.IoError);
	}

	[Fact]
	public void Blank_line_and_eof_leave_previous_public_diagnostics_unchanged()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "\n";
		platform.Store.PublishedDiagnostics = new ShellCommandDiagnostics
		{
			ReturnCode = (int)ShellCommandResult.Error,
			IoError = (int)DOS.Error.BadNumber,
		};
		var frame = InitializeFrame(ref platform);
		var workspace = CreateWorkspace();
		Assert.Equal(ShellScriptStepStatus.Empty,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal(ShellScriptStepStatus.EndOfFile,
			ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
		Assert.Equal(0, platform.Store.DiagnosticsPublishCount);
		Assert.Equal((int)ShellCommandResult.Error, platform.Store.PublishedDiagnostics.ReturnCode);
		Assert.Equal((int)DOS.Error.BadNumber, platform.Store.PublishedDiagnostics.IoError);
	}

	private static ShellScriptStepWorkspace CreateDiagnosticWorkspace()
	{
		var command = CreateCommandWorkspace();
		var redirection = new ShellRedirectionWorkspace(new APTR(1600), 256,
			new APTR(1900), 64, new APTR(2000), 64, new APTR(2100), 64);
		return new ShellScriptStepWorkspace(new APTR(1100), 256,
			new APTR(1400), 64, in command, in redirection);
	}

	[Fact]
	public void Start_keeps_the_cli_failure_limit_changed_by_the_script()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Failat 21\nEcho hello\n";
		ShellScriptFrameState initial = new()
		{
			Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
			Error = new BPTR(1), CurrentLine = 1, Flags = ShellScriptFrameFlags.Active,
		};
		ShellScriptStepWorkspace workspace = CreateWorkspace();
		ShellScriptStartRequest request = new(new APTR(3000), in initial, in workspace, 5);
		var result = ShellScriptEngine.Start(ref platform, in request);
		Assert.Equal(ShellScriptStepStatus.EndOfFile, result.Status);
		Assert.Equal(21u, platform.Store.FailureLimit);
		Assert.Equal("hello\n", platform.Store.OutputText);
	}

	[Fact]
	public void Start_initializes_the_guest_frame_before_running_startup_script()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Echo hello\n";
		ShellScriptFrameState initial = new()
		{
			Cli = new APTR(8),
			Input = new BPTR(1),
			Output = new BPTR(1),
			Error = new BPTR(1),
			CurrentLine = 1,
			Flags = ShellScriptFrameFlags.Active,
		};
		ShellScriptStepWorkspace workspace = CreateWorkspace();
		ShellScriptStartRequest request = new(
			new APTR(3000), in initial, in workspace, 4);

		var result = ShellScriptEngine.Start(ref platform, in request);

		Assert.Equal(ShellScriptStepStatus.EndOfFile, result.Status);
		Assert.Equal((int)ShellCommandResult.Ok, result.Result);
		Assert.Equal(2u, result.Steps);
		Assert.Equal("hello\n", platform.Store.OutputText);
		Assert.True(ShellScriptFrameCodec.TryRead(
			ref platform, request.Frame, out var state));
		Assert.Equal(2u, state.CurrentLine);
		Assert.Equal(APTR.Null, platform.Store.BoundFrame);
		Assert.Equal(APTR.Null, platform.Store.BoundCli);
	}

	[Fact]
	public void Start_rejects_an_invalid_workspace_without_publishing_a_frame()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		ShellScriptFrameState initial = new()
		{
			Cli = new APTR(8),
			Input = new BPTR(1),
			Output = new BPTR(1),
			Error = new BPTR(1),
			CurrentLine = 1,
			Flags = ShellScriptFrameFlags.Active,
		};
		ShellScriptStepWorkspace workspace = default;
		ShellScriptStartRequest request = new(
			new APTR(3000), in initial, in workspace, 4);

		var result = ShellScriptEngine.Start(ref platform, in request);

		Assert.Equal(ShellScriptStepStatus.InvalidFrame, result.Status);
		Assert.Equal(0u, result.Steps);
		Assert.False(ShellScriptFrameCodec.TryRead(
			ref platform, request.Frame, out _));
	}

	[Fact]
	public void Run_consumes_startup_script_until_eof_without_managed_state()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Echo hello\nexternal command\n";
		APTR frame = InitializeFrame(ref platform);
		ShellScriptStepWorkspace workspace = CreateWorkspace();

		var result = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);

		Assert.Equal(ShellScriptStepStatus.EndOfFile, result.Status);
		Assert.Equal((int)ShellCommandResult.Ok, result.Result);
		Assert.Equal(3u, result.Steps);
		Assert.Equal(1, platform.Store.ScriptExecuteCount);
	}

	[Theory]
	[InlineData(".KEY value\n", true)]
	[InlineData(".key value\n", true)]
	[InlineData(".KEY value", true)]
	[InlineData("Echo ordinary\n", false)]
	[InlineData("; comment\n.KEY value\n", false)]
	public void Pre_scan_reports_only_first_line_key_storage(string script, bool expected)
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = script;
		var frame = InitializePreScanFrame(ref platform, APTR.Null, 0);
		var source = platform.Store.PutAt(7700, "S:scan");
		var workspace = CreateWorkspace();
		var result = ShellScriptPreScanner.Prepare(ref platform, new APTR(8), frame,
			new BPTR(1), source, 6, new APTR(7800), 64, in workspace, out var needed);
		Assert.NotEqual(ShellScriptPreScanResult.Failed, result);
		Assert.Equal(expected, needed);
	}

	[Fact]
	public void Pre_scan_keeps_a_no_dot_script_on_its_original_reader()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Echo direct\n";
		APTR frame = InitializePreScanFrame(ref platform, APTR.Null, 0);
		APTR sourcePath = platform.Store.PutAt(7700, "S:direct");
		ShellScriptStepWorkspace workspace = CreateWorkspace();

		var result = ShellScriptPreScanner.Prepare(ref platform, new APTR(8),
			frame, new BPTR(1), sourcePath, 8, new APTR(7800), 64,
			in workspace);

		Assert.Equal(ShellScriptPreScanResult.Direct, result);
		Assert.Equal(1, platform.Store.RedirectionOpenCount);
		Assert.Equal(1, platform.Store.RedirectionCloseCount);
		Assert.Equal(string.Empty, platform.Store.OutputText);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var state));
		Assert.Equal(0u, state.ScriptKeyTemplateLength);
	}

	[Fact]
	public void Pre_scan_preserves_late_brackets_for_source_ordered_dispatch()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.AcceptScriptKeyTemplate = true;
		platform.Store.ScriptText = ".KEY filename/A\nEcho {filename}\n.BRA {\n.KET }\n";
		APTR arguments = platform.Store.PutAt(3500, " value");
		APTR frame = InitializePreScanFrame(ref platform, arguments, 6);
		APTR sourcePath = platform.Store.PutAt(7700, "S:dot");
		APTR temporaryPath = new(7800);
		ShellScriptStepWorkspace workspace = CreateWorkspace();

		var result = ShellScriptPreScanner.Prepare(ref platform, new APTR(8),
			frame, new BPTR(1), sourcePath, 5, temporaryPath, 64,
			in workspace);

		Assert.Equal(ShellScriptPreScanResult.Transformed, result);
		Assert.Equal(".KEY filename/A\nEcho {filename}\n.BRA {\n.KET }\n",
			platform.Store.OutputText);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var state));
		Assert.Equal(0u, state.ScriptKeyTemplateLength);
	}

	[Fact]
	public void Pre_scan_short_write_deletes_the_unpublished_work_file()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.AcceptScriptKeyTemplate = true;
		platform.Store.ShortWrite = true;
		platform.Store.ScriptText = ".KEY filename/A\nEcho <filename>\n";
		APTR arguments = platform.Store.PutAt(3500, " value");
		APTR frame = InitializePreScanFrame(ref platform, arguments, 6);
		APTR sourcePath = platform.Store.PutAt(7700, "S:short");
		ShellScriptStepWorkspace workspace = CreateWorkspace();

		var result = ShellScriptPreScanner.Prepare(ref platform, new APTR(8),
			frame, new BPTR(1), sourcePath, 7, new APTR(7800), 64,
			in workspace);

		Assert.Equal(ShellScriptPreScanResult.Failed, result);
		Assert.Equal(1, platform.Store.ScriptDeleteCount);
		Assert.StartsWith("T:Execute.", platform.Store.LastDeletedScriptPath);
		Assert.Equal(3, platform.Store.RedirectionCloseCount);
	}

	[Fact]
	public void Pre_scan_preserves_a_late_default_for_source_ordered_dispatch()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.AcceptScriptKeyTemplate = true;
		platform.Store.ScriptText = ".KEY filename\nEcho <filename>\n.DEF filename fallback\n";
		APTR frame = InitializePreScanFrame(ref platform, APTR.Null, 0);
		APTR sourcePath = platform.Store.PutAt(7700, "S:default");
		ShellCommandWorkspace command = CreateCommandWorkspace();
		ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
			new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
		ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
			new APTR(1400), 64, in command, in redirection);

		var result = ShellScriptPreScanner.Prepare(ref platform, new APTR(8),
			frame, new BPTR(1), sourcePath, 9, new APTR(7800), 64,
			in workspace);

		Assert.Equal(ShellScriptPreScanResult.Transformed, result);
		Assert.Equal(".KEY filename\nEcho <filename>\n.DEF filename fallback\n",
			platform.Store.OutputText);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var state));
		Assert.Equal(0u, state.ScriptKeyTemplateLength);
	}

	[Fact]
	public void Foreground_external_line_yields_and_resumes_after_child_completion()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "external command\nEcho after\n";
		platform.Store.ScriptExternalPending = true;
		APTR frame = InitializeFrame(ref platform);
		ShellScriptStepWorkspace workspace = CreateWorkspace();

		var waiting = ShellScriptEngine.Step(ref platform, frame,
			in workspace, out var first);

		Assert.Equal(ShellScriptStepStatus.Waiting, waiting);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var pendingFrame));
		Assert.Equal(1u, pendingFrame.CurrentLine);
		Assert.True(pendingFrame.PendingCommand.IsNotNull);

		platform.Store.ScriptExternalPending = false;
		platform.Store.ContinuationObservedState =
			ShellProcessContinuationState.Completed;
		platform.Store.ContinuationResult = 7;
		var resumed = ShellScriptEngine.Step(ref platform, frame,
			in workspace, out var second);

		Assert.Equal(ShellScriptStepStatus.Executed, resumed);
		Assert.Equal(7, second.CommandResult);
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var afterChild));
		Assert.Equal(2u, afterChild.CurrentLine);
		Assert.Equal(APTR.Null, afterChild.PendingCommand);
		Assert.Equal(1, platform.Store.ContinuationReleaseCount);
	}

    [Fact]
    public void Key_substitution_survives_a_pending_external_child()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptExternalPending = true;
        platform.Store.ScriptExternalContinuation = new APTR(64);
        platform.Store.ScriptText = ".KEY filename/A\nexternal <filename>\n";
        APTR arguments = platform.Store.PutAt(3500, " value");
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptArguments = arguments,
            ScriptArgumentLength = 6, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Waiting,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("external value", platform.Store.LastScriptExternalCommand);
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
            out var pending));
        Assert.Equal("filename/A", platform.Store.ReadText(
            pending.ScriptKeyTemplate, pending.ScriptKeyTemplateLength));

        platform.Store.ScriptExternalPending = false;
        platform.Store.ContinuationObservedState =
            ShellProcessContinuationState.Completed;
        platform.Store.ContinuationResult = 3;
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace,
                out var resumed));
        Assert.Equal(3, resumed.CommandResult);
        Assert.Equal(1, platform.Store.ContinuationReleaseCount);
    }

	[Fact]
	public void Run_stops_at_explicit_step_limit_and_preserves_frame()
	{
		EchoCommandTests.TestShellPlatform platform = new();
		platform.Store.ScriptText = "Echo one\nEcho two\n";
		APTR frame = InitializeFrame(ref platform);
		ShellScriptStepWorkspace workspace = CreateWorkspace();

		var result = ShellScriptEngine.Run(ref platform, frame, in workspace, 1);

		Assert.Equal(ShellScriptStepStatus.StepLimit, result.Status);
		Assert.Equal((int)ShellCommandResult.Ok, result.Result);
		Assert.Equal(1u, result.Steps);
		Assert.True(ShellScriptFrameCodec.TryRead(
			ref platform, frame, out var state));
		Assert.Equal(2u, state.CurrentLine);
	}

	[Fact]
	public void Steps_internal_and_external_lines_then_reports_eof()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo hello\nexternal command\n";
        APTR frame = InitializeFrame(ref platform);
        ShellScriptStepWorkspace workspace = CreateWorkspace();

        var status = ShellScriptEngine.Step(
            ref platform, frame, in workspace, out var first);

        Assert.Equal(ShellScriptStepStatus.Executed, status);
        Assert.Equal(ShellInternalCommand.Echo, first.Command);
        Assert.Equal((int)ShellCommandResult.Ok, first.CommandResult);
        Assert.Equal("hello\n", platform.Store.OutputText);
        Assert.Equal(2u, ReadLine(ref platform, frame));

        status = ShellScriptEngine.Step(
            ref platform, frame, in workspace, out var second);

        Assert.Equal(ShellScriptStepStatus.Executed, status);
        Assert.Equal(ShellInternalCommand.Unknown, second.Command);
        Assert.Equal("external command", platform.Store.LastScriptExternalCommand);
        Assert.Equal("external", platform.Store.LastScriptCommandName);
        Assert.Equal("command", platform.Store.LastScriptArgumentTail);
        Assert.Equal(1, platform.Store.ScriptExecuteCount);
        Assert.Equal(1, platform.Store.ScriptLookupCount);
        Assert.Equal(ShellScriptLookupKind.CommandPath,
            platform.Store.LastScriptLookupKind);
        Assert.Equal(ShellScriptLookupOrigin.CommandPath,
            platform.Store.LastScriptLookupOrigin);

        status = ShellScriptEngine.Step(
            ref platform, frame, in workspace, out var eof);

        Assert.Equal(ShellScriptStepStatus.EndOfFile, status);
        Assert.Equal(1, platform.Store.ScriptExecuteCount);
        Assert.Equal((int)ShellCommandResult.Ok, eof.CommandResult);
    }

    [Fact]
    public void First_key_line_is_copied_and_validated_against_the_owned_tail()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename/A\nEcho later\n";
        APTR arguments = platform.Store.PutAt(3500, " value");
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptArguments = arguments,
            ScriptArgumentLength = 6, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellScriptStepWorkspace workspace = CreateWorkspace();

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
            out var state));
        Assert.Equal("filename/A", platform.Store.ReadText(
            state.ScriptKeyTemplate, state.ScriptKeyTemplateLength));
        Assert.Equal(10u, state.ScriptKeyTemplateLength);
        Assert.Equal(1, platform.Store.ReadArgsCount);
        Assert.Equal(1, platform.Store.FreeArgsCount);
    }

    [Fact]
    public void Key_template_substitutes_the_reparsed_tail_before_dispatch()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename/A\nEcho <filename>\n";
        APTR arguments = platform.Store.PutAt(3500, " value");
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptArguments = arguments,
            ScriptArgumentLength = 6, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("value\n", platform.Store.OutputText);
        Assert.Equal(3, platform.Store.ReadArgsCount);
        Assert.Equal(3, platform.Store.FreeArgsCount);
    }

    [Fact]
    public void Def_supplies_a_default_when_key_argument_is_absent()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DEF filename \"fallback value\"\nEcho <filename>\n";
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("fallback value\n", platform.Store.OutputText);
        Assert.Equal(3, platform.Store.ReadArgsCount);
        Assert.Equal(3, platform.Store.FreeArgsCount);
    }

    [Fact]
    public void Empty_equals_default_suppresses_the_expanded_line()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DEF filename=\nEcho \"X<filename>Y\"\nEcho AFTER\n";
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("AFTER\n", platform.Store.OutputText);
    }

    [Fact]
    public void Whitespace_empty_default_suppresses_the_expanded_line()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DEF filename \nEcho \"X<filename>Y\"\nEcho AFTER\n";
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("AFTER\n", platform.Store.OutputText);
    }

    [Fact]
    public void Whitespace_default_ignores_surplus_value_tokens()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DEF filename first second\nEcho VALUE:<filename>\n";
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("VALUE:first\n", platform.Store.OutputText);
    }

    [Fact]
    public void Equals_default_ignores_surplus_value_tokens()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DEF filename=first second\nEcho VALUE:<filename>\n";
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("VALUE:first\n", platform.Store.OutputText);
    }

    [Fact]
    public void Bare_default_is_a_noop()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DEF\nEcho SHOULD-RUN\n";
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("SHOULD-RUN\n", platform.Store.OutputText);
    }

    [Fact]
    public void Empty_default_name_stops_the_script_with_error()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DEF =fallback\nEcho SHOULD-RUN\n";
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        var run = ShellScriptEngine.Run(ref platform, frame, in workspace, 8);

        Assert.Equal(ShellScriptStepStatus.Malformed, run.Status);
        Assert.Equal((int)ShellCommandResult.Error, run.Result);
        Assert.Equal(string.Empty, platform.Store.OutputText);
    }

    [Fact]
    public void Explicit_key_argument_overrides_an_equals_default()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DEF filename=fallback\nEcho <filename>\n";
        APTR arguments = platform.Store.PutAt(3500, " explicit");
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptArguments = arguments,
            ScriptArgumentLength = 9, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("explicit\n", platform.Store.OutputText);
        Assert.Equal(3, platform.Store.ReadArgsCount);
        Assert.Equal(3, platform.Store.FreeArgsCount);
    }

    [Fact]
    public void Duplicate_def_keeps_the_first_value_and_runs_later_lines()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DEF filename first\n.DEF filename second\nEcho X<filename>\n";
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out var result));
        Assert.Equal(ShellInternalCommand.Echo, result.Command);
        Assert.Equal(3, platform.Store.ReadArgsCount);
        Assert.Equal((int)ShellCommandResult.Ok, result.CommandResult);
        Assert.Equal("Xfirst\n", platform.Store.OutputText);
    }

    [Fact]
    public void Undeclared_def_is_ignored_and_later_lines_run()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DEF missing fallback\nEcho SHOULD-RUN\n";
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("SHOULD-RUN\n", platform.Store.OutputText);
    }

    [Fact]
    public void Key_expansion_uses_a_directly_defined_nonempty_default()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        APTR template = platform.Store.PutAt(3600, "filename");
        platform.WriteUInt8(template, 8, 0);
        platform.Clear(new APTR(template.Raw + 9),
            ShellScriptKeyExpansion.TemplateBufferCapacity - 9);
        APTR name = platform.Store.PutAt(4200, "filename");
        APTR value = platform.Store.PutAt(4300, "first");
        APTR source = platform.Store.PutAt(1100, "Echo <filename>");

        Assert.True(ShellScriptKeyExpansion.TryInitializeDirectiveState(
            ref platform, template, 8));
        Assert.True(ShellScriptKeyExpansion.TryDefineDefault(ref platform,
            template, 8, name, 8, value, 5));
        Assert.True(ShellScriptKeyExpansion.TryExpand(ref platform, source,
            15, APTR.Null, 0, template, 8, new APTR(1000), 96,
            new APTR(1600), 256, out var length));
        Assert.Equal(10u, length);
        Assert.Equal("Echo first", platform.Store.ReadText(new APTR(1600),
            length));
    }

    [Fact]
    public void Key_expansion_replaces_shell_number_placeholder()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        APTR template = platform.Store.PutAt(3600, "filename");
        platform.WriteUInt8(template, 8, 0);
        platform.Clear(new APTR(template.Raw + 9),
            ShellScriptKeyExpansion.TemplateBufferCapacity - 9);
        APTR source = platform.Store.PutAt(1100, "Echo <$$>");

        Assert.True(ShellScriptKeyExpansion.TryInitializeDirectiveState(
            ref platform, template, 8));
        Assert.True(ShellScriptKeyExpansion.TryExpand(ref platform, source,
            9, APTR.Null, 0, template, 8, new APTR(1000), 96,
            2_147_483_647u, new APTR(1600), 256, out var length));
        Assert.Equal(15u, length);
        Assert.Equal("Echo 2147483647", platform.Store.ReadText(
            new APTR(1600), length));
    }

    [Fact]
    public void Bra_and_ket_change_the_substitution_delimiters()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename/A\nEcho {filename}\n.BRA {\n.KET }\nEcho \"<literal>\" {filename}\n";
        APTR arguments = platform.Store.PutAt(3500, " value");
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptArguments = arguments,
            ScriptArgumentLength = 6, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("{filename}\n<literal> value\n", platform.Store.OutputText);
    }

    [Fact]
    public void Dol_changes_the_per_reference_default_separator()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename\n.DOL #\nEcho <filename#fallback>\n";
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("fallback\n", platform.Store.OutputText);
    }

    [Fact]
    public void Dot_changes_the_prefix_for_following_directives()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.AcceptScriptKeyTemplate = true;
        platform.Store.ScriptText = ".KEY filename/A\n.DOT !\n!BRA {\n!KET }\nEcho {filename}\n";
        APTR arguments = platform.Store.PutAt(3500, " value");
        APTR template = new(3600);
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
            Error = new BPTR(1), CurrentLine = 1,
            Flags = ShellScriptFrameFlags.Active, ScriptArguments = arguments,
            ScriptArgumentLength = 6, ScriptKeyTemplate = template,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
            in initial));
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(new APTR(1600), 256,
            new APTR(2200), 64, new APTR(2300), 64, new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptStepWorkspace workspace = new(new APTR(1100), 256,
            new APTR(1400), 64, in command, in redirection, in alias);

        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Empty,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("value\n", platform.Store.OutputText);
    }

    [Fact]
    public void Skipping_suppresses_normal_commands_but_allows_control_commands()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo hidden\nElse\n";
        APTR frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.Active | ShellScriptFrameFlags.Skipping |
            ShellScriptFrameFlags.ConditionFalse);
        ShellScriptStepWorkspace workspace = CreateWorkspace();

        var status = ShellScriptEngine.Step(
            ref platform, frame, in workspace, out var skipped);

        Assert.Equal(ShellScriptStepStatus.Skipped, status);
        Assert.Equal(ShellInternalCommand.Echo, skipped.Command);
        Assert.Equal(string.Empty, platform.Store.OutputText);
        Assert.Equal(0, platform.Store.ScriptExecuteCount);

        status = ShellScriptEngine.Step(
            ref platform, frame, in workspace, out var control);

        Assert.Equal(ShellScriptStepStatus.Executed, status);
        Assert.Equal(ShellInternalCommand.Else, control.Command);
        Assert.Equal(ShellControlAction.Else,
            platform.Store.LastControlAction);
        Assert.Equal(1, platform.Store.ControlCount);
    }

    [Fact]
    public void Command_syntax_error_records_error_and_advances()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "\"unterminated\n";
        APTR frame = InitializeFrame(ref platform);
        ShellScriptStepWorkspace workspace = CreateWorkspace();

        var status = ShellScriptEngine.Step(
            ref platform, frame, in workspace, out var result);

        Assert.Equal(ShellScriptStepStatus.CommandSyntaxError, status);
        Assert.Equal((int)ShellCommandResult.Error, result.CommandResult);
        Assert.True(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out var state));
        Assert.Equal((int)ShellCommandResult.Error, state.LastResult);
        Assert.Equal((uint)2, state.CurrentLine);
    }

    [Fact]
    public void Rejects_inactive_frames_and_platform_line_failures()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo hello\n";
        APTR frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.None);
        ShellScriptStepWorkspace workspace = CreateWorkspace();

        var status = ShellScriptEngine.Step(
            ref platform, frame, in workspace, out var invalid);
        Assert.Equal(ShellScriptStepStatus.InvalidFrame, status);
        Assert.Equal(ShellInternalCommand.Unknown, invalid.Command);

        frame = InitializeFrame(ref platform);
        platform.Store.ScriptReadFailure = true;
        status = ShellScriptEngine.Step(
            ref platform, frame, in workspace, out var failed);
        Assert.Equal(ShellScriptStepStatus.PlatformFailure, status);
        Assert.Equal((int)ShellCommandResult.Error, failed.CommandResult);
    }

    [Theory]
    [InlineData(1u, 1100u, 256u, true)]
    [InlineData(2u, 1100u, 256u, false)]
    [InlineData(1u, 1104u, 256u, false)]
    [InlineData(1u, 1100u, 257u, false)]
    public void Step_records_line_metadata_only_for_the_matching_guest_input_record(
        uint handle, uint buffer, uint capacity, bool matches)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo hello\n";
        APTR frame = InitializeFrame(ref platform);
        APTR inputRecord = new(2800);
        ShellScriptInputState input = new()
        {
            Handle = new BPTR(handle),
            Buffer = new APTR(buffer),
            Capacity = capacity,
            Line = 9,
            Offset = 17,
        };
        Assert.True(ShellScriptInputCodec.Initialize(
            ref platform, inputRecord, in input));
        Assert.True(ShellScriptFrameCodec.TrySetInputState(
            ref platform, frame, inputRecord));
        ShellScriptStepWorkspace workspace = CreateWorkspace();

        Assert.Equal(matches ? ShellScriptStepStatus.Executed : ShellScriptStepStatus.PlatformFailure,
            ShellScriptEngine.Step(ref platform, frame, in workspace,
                out _));
        Assert.True(ShellScriptInputCodec.TryRead(
            ref platform, inputRecord, out var recorded));
        Assert.Equal(matches ? 10u : 0u, recorded.Length);
        Assert.Equal(matches ? 1u : 9u, recorded.Line);
        Assert.Equal(matches ? 0u : 17u, recorded.Offset);
        Assert.Equal((uint)0, recorded.Cursor);
    }

    [Fact]
    public void Step_expands_a_DOS_owned_alias_before_internal_resolution()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "ll\n";
        platform.Store.ScriptAliasReplacement = "Echo hello";
        APTR frame = InitializeFrame(ref platform);
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = default;
        ShellScriptAliasWorkspace alias = new(new APTR(1600), 256);
        ShellScriptStepWorkspace workspace = new(
            new APTR(1100),
            256,
            new APTR(1400),
            64,
            in command,
            in redirection,
            in alias);

        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace,
                out var result));
        Assert.Equal(ShellInternalCommand.Echo, result.Command);
        Assert.Equal("ll", platform.Store.LastScriptAliasSource);
        Assert.Equal(1, platform.Store.ScriptAliasExpansionCount);
        Assert.Equal("hello\n", platform.Store.OutputText);
    }

    [Fact]
    public void Step_passes_platform_lookup_classification_and_path_to_external_execution()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "residentcmd\n";
        platform.Store.ScriptLookupKind = ShellScriptLookupKind.Resident;
        platform.Store.ScriptLookupPath = "SYS:Libs/residentcmd";
        APTR frame = InitializeFrame(ref platform);
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = default;
        ShellScriptAliasWorkspace alias = default;
        ShellScriptLookupWorkspace lookup = new(new APTR(2200), 128);
        ShellScriptStepWorkspace workspace = new(
            new APTR(1100), 256,
            new APTR(1400), 64,
            in command,
            in redirection,
            in alias,
            in lookup);

        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace,
                out var result));
        Assert.Equal(ShellInternalCommand.Unknown, result.Command);
        Assert.Equal("residentcmd", platform.Store.LastScriptLookupName);
        Assert.Equal(ShellScriptLookupKind.Resident,
            platform.Store.LastScriptLookupKind);
        Assert.Equal(ShellScriptLookupOrigin.Resident,
            platform.Store.LastScriptLookupOrigin);
        Assert.Equal("SYS:Libs/residentcmd",
            platform.Store.LastScriptResolvedPath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Append_redirection_reaches_the_output_open_operation(bool enableAliasExpansion)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo second >>SYS:out\n";
        APTR frame = InitializeFrame(ref platform);
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(
            new APTR(1600), 256,
            new APTR(2200), 64,
            new APTR(2300), 64,
            new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = enableAliasExpansion
            ? new ShellScriptAliasWorkspace(new APTR(1900), 256) : default;
        ShellScriptLookupWorkspace lookup = default;
        ShellScriptStepWorkspace workspace = new(
            new APTR(1100), 256, new APTR(1400), 64,
            in command, in redirection, in alias, in lookup);

        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace, out _));
        Assert.Equal("SYS:out", platform.Store.RedirectionOutputPath);
        Assert.Equal(1u, platform.Store.RedirectionOutputAppend);
        Assert.Equal("second\n", platform.Store.OutputText);
    }

    [Fact]
    public void Alias_expansion_is_the_source_for_following_redirection_parse()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "ll\n";
        platform.Store.ScriptAliasReplacement = "Echo hello >out";
        APTR frame = InitializeFrame(ref platform);
        ShellCommandWorkspace command = CreateCommandWorkspace();
        ShellRedirectionWorkspace redirection = new(
            new APTR(1600), 256,
            new APTR(2200), 64,
            new APTR(2300), 64,
            new APTR(2400), 64);
        ShellScriptAliasWorkspace alias = new(new APTR(1900), 256);
        ShellScriptLookupWorkspace lookup = default;
        ShellScriptStepWorkspace workspace = new(
            new APTR(1100), 256,
            new APTR(1400), 64,
            in command,
            in redirection,
            in alias,
            in lookup);

        Assert.Equal(ShellScriptStepStatus.Executed,
            ShellScriptEngine.Step(ref platform, frame, in workspace,
                out var result));
        Assert.Equal(ShellInternalCommand.Echo, result.Command);
        Assert.Equal("out", platform.Store.RedirectionOutputPath);
        Assert.Equal("hello\n", platform.Store.OutputText);
    }

    [Fact]
    public void Step_acknowledges_ctrl_c_before_reading_a_script_line()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo ignored\n";
        platform.Store.ScriptSignalFlags = ShellScriptSignalFlags.CtrlC;
        platform.Store.ScriptSignalResult = 130;
        platform.Store.ScriptSignalSequence = 7;
        APTR signalRecord = new(2800);
        ShellScriptSignalState signalState = default;
        Assert.True(ShellScriptSignalCodec.Initialize(
            ref platform, signalRecord, in signalState));
        APTR frame = InitializeFrame(ref platform,
            ShellScriptFrameFlags.Active, signalRecord);
        ShellScriptStepWorkspace workspace = CreateWorkspace();

        Assert.Equal(ShellScriptStepStatus.Interrupted,
            ShellScriptEngine.Step(ref platform, frame, in workspace,
                out var result));
        Assert.Equal(130, result.CommandResult);
        Assert.Equal(1, platform.Store.ScriptSignalPollCount);
        Assert.Equal(1, platform.Store.ScriptSignalAcknowledgeCount);
        Assert.Equal(0, platform.Store.ScriptExecuteCount);
        Assert.True(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out var frameState));
        Assert.True((frameState.Flags &
            ShellScriptFrameFlags.QuitRequested) != 0);
        Assert.Equal(130, frameState.QuitResult);
        Assert.Equal((uint)1, frameState.CurrentLine);
        Assert.True(ShellScriptSignalCodec.TryRead(
            ref platform, signalRecord, out var recorded));
        Assert.Equal((uint)7, recorded.AcknowledgedSequence);
        Assert.Equal(ShellScriptSignalFlags.None, recorded.Pending);
    }

    [Fact]
    public void Step_marks_a_terminated_frame_inactive_without_consuming_input()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ScriptText = "Echo ignored\n";
        platform.Store.ScriptSignalFlags = ShellScriptSignalFlags.Terminated;
        platform.Store.ScriptSignalResult = -9;
        APTR frame = InitializeFrame(ref platform);
        platform.Store.ScriptSignalSequence = 4;
        Assert.True(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out var before));
        ShellScriptStepWorkspace workspace = CreateWorkspace();

        Assert.Equal(ShellScriptStepStatus.Terminated,
            ShellScriptEngine.Step(ref platform, frame, in workspace,
                out var result));
        Assert.Equal(-9, result.CommandResult);
        Assert.Equal(0, platform.Store.ScriptExecuteCount);
        Assert.True(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out var after));
        Assert.False((after.Flags & ShellScriptFrameFlags.Active) != 0);
        Assert.True((after.Flags & ShellScriptFrameFlags.EndRequested) != 0);
        Assert.Equal(before.CurrentLine, after.CurrentLine);
    }

	private static APTR InitializeFrame(
        ref EchoCommandTests.TestShellPlatform platform,
        ShellScriptFrameFlags flags = ShellScriptFrameFlags.Active,
        APTR signalState = default)
    {
        APTR frame = new(3000);
        ShellScriptFrameState state = new()
        {
            Cli = new APTR(8),
            Input = new BPTR(1),
            Output = new BPTR(1),
            Error = new BPTR(1),
            CurrentLine = 1,
            Flags = flags,
            SignalState = signalState,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(
            ref platform, frame, in state));
        return frame;
	}

	private static APTR InitializePreScanFrame(
		ref EchoCommandTests.TestShellPlatform platform, APTR arguments,
		uint argumentLength)
	{
		APTR frame = new(3000);
		ShellScriptFrameState state = new()
		{
			Cli = new APTR(8), Input = new BPTR(1), Output = new BPTR(1),
			Error = new BPTR(1), CurrentLine = 1,
			Flags = ShellScriptFrameFlags.Active, ScriptArguments = arguments,
			ScriptArgumentLength = argumentLength, ScriptKeyTemplate = new APTR(3600),
		};
		Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame,
			in state));
		return frame;
	}

    private static ShellScriptStepWorkspace CreateWorkspace()
    {
        ShellCommandWorkspace command = CreateCommandWorkspace();
        var workspace = new ShellScriptStepWorkspace(
            new APTR(1100),
            256,
            new APTR(1400),
            64,
            in command);
		workspace.PromptTemplate = new APTR(5000);
		workspace.PromptTemplateCapacity = 256;
		workspace.PromptCapturePath = new APTR(5300);
		workspace.PromptCapturePathCapacity = 512;
		return workspace;
    }

	private static ShellScriptStepWorkspace CreatePromptWorkspace()
	{
		var command = CreateCommandWorkspace();
		var redirection = new ShellRedirectionWorkspace(new APTR(1500), 1024,
			new APTR(2600), 256, new APTR(2900), 256, new APTR(3200), 256);
		var alias = new ShellScriptAliasWorkspace(new APTR(3500), 1024);
		var lookup = new ShellScriptLookupWorkspace(new APTR(4600), 256);
		var workspace = new ShellScriptStepWorkspace(new APTR(1100), 256,
			new APTR(1400), 64, in command, in redirection, in alias, in lookup);
		workspace.PromptTemplate = new APTR(5000);
		workspace.PromptTemplateCapacity = 256;
		workspace.PromptCapturePath = new APTR(5300);
		workspace.PromptCapturePathCapacity = 512;
		return workspace;
	}

    private static ShellCommandWorkspace CreateCommandWorkspace() =>
        new(
            new APTR(400), 96,
            new APTR(520), 96,
            new APTR(640), 96,
            new APTR(760), 96,
            new APTR(880), 96,
            new APTR(1000), 96);

    private static uint ReadLine(
        ref EchoCommandTests.TestShellPlatform platform,
        APTR frame)
    {
        Assert.True(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out var state));
        return state.CurrentLine;
    }
}

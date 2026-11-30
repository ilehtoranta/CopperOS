using System.Runtime.InteropServices;
using Amiga;
using CopperOS.Shell;

namespace CopperOS.Commands.Tests;

public sealed class ShellScriptFrameTests
{
    [Fact]
    public void Native_frame_payload_matches_portable_record_layout()
    {
        var words = new[]
        {
            nameof(ShellScriptFrameState.Parent), nameof(ShellScriptFrameState.Cli),
            nameof(ShellScriptFrameState.Input), nameof(ShellScriptFrameState.Output),
            nameof(ShellScriptFrameState.Error), nameof(ShellScriptFrameState.CurrentDirectory),
            nameof(ShellScriptFrameState.CurrentLine), nameof(ShellScriptFrameState.CurrentOffset),
            nameof(ShellScriptFrameState.FailureLimit), nameof(ShellScriptFrameState.LastResult),
            nameof(ShellScriptFrameState.QuitResult), nameof(ShellScriptFrameState.Condition),
            nameof(ShellScriptFrameState.Control), nameof(ShellScriptFrameState.Flags),
            nameof(ShellScriptFrameState.LabelCount), nameof(ShellScriptFrameState.ControlTop),
            nameof(ShellScriptFrameState.InputState), nameof(ShellScriptFrameState.LabelTop),
            nameof(ShellScriptFrameState.SignalState), nameof(ShellScriptFrameState.PendingCommand),
            nameof(ShellScriptFrameState.PendingNextLine), nameof(ShellScriptFrameState.PendingNextOffset),
            nameof(ShellScriptFrameState.ScriptArguments), nameof(ShellScriptFrameState.ScriptArgumentLength),
            nameof(ShellScriptFrameState.ScriptKeyTemplate), nameof(ShellScriptFrameState.ScriptKeyTemplateLength),
        };
        for (var i = 0; i < words.Length; i++)
            Assert.Equal(i * 4, Marshal.OffsetOf<ShellScriptFrameState>(words[i]).ToInt32());
        Assert.Equal(104, Marshal.OffsetOf<ShellScriptFrameState>(nameof(ShellScriptFrameState.PromptExpansion)).ToInt32());
        Assert.Equal(124, Marshal.OffsetOf<ShellScriptFrameState>(nameof(ShellScriptFrameState.DeferredCommand)).ToInt32());
        Assert.Equal(ShellScriptFrameCodec.Size, 8u + (uint)Marshal.SizeOf<ShellScriptFrameState>());
    }

    [Fact]
    public void Frame_codec_round_trips_state_and_control_transitions()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Parent = new APTR(100),
            Cli = new APTR(120),
            Input = new BPTR(2),
            Output = new BPTR(3),
            Error = new BPTR(4),
            CurrentDirectory = new BPTR(5),
            Flags = ShellScriptFrameFlags.Active,
            FailureLimit = 10,
            LastResult = 0,
        };

        Assert.True(ShellScriptFrameCodec.Initialize(
            ref platform, frame, in initial));
        Assert.True(ShellScriptFrameCodec.TryRecordResult(
            ref platform, frame, -5));
        Assert.True(ShellScriptFrameCodec.TryRecordCondition(
            ref platform, frame, 2, 1));
        Assert.True(ShellScriptFrameCodec.TrySetCondition(
            ref platform, frame, 3));
        Assert.True(ShellScriptFrameCodec.TrySetFailureLimit(
            ref platform, frame, 20));
        Assert.True(ShellScriptFrameCodec.TryAdvance(
            ref platform, frame, 7, 128));
        Assert.True(ShellScriptFrameCodec.TryReplaceInput(
            ref platform, frame, new BPTR(6)));
        Assert.True(ShellScriptFrameCodec.TrySetControlTop(
            ref platform, frame, new APTR(3400)));
        Assert.True(ShellScriptFrameCodec.TryIncrementLabelCount(
            ref platform, frame));
        Assert.True(ShellScriptFrameCodec.TryRecordControl(
            ref platform, frame, ShellControlAction.Quit, 17));

        Assert.True(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out var state));
        Assert.Equal(new APTR(100), state.Parent);
        Assert.Equal(new APTR(120), state.Cli);
        Assert.Equal((uint)1, state.CurrentLine);
        Assert.Equal((uint)0, state.CurrentOffset);
        Assert.Equal(new BPTR(6), state.Input);
        Assert.Equal((uint)20, state.FailureLimit);
        Assert.Equal(-5, state.LastResult);
        Assert.Equal(17, state.QuitResult);
        Assert.Equal((uint)3, state.Condition);
        Assert.Equal(ShellScriptFrameControl.Quit, state.Control);
        Assert.True((state.Flags & ShellScriptFrameFlags.ConditionFalse) != 0);
        Assert.True((state.Flags & ShellScriptFrameFlags.Skipping) != 0);
        Assert.True((state.Flags & ShellScriptFrameFlags.QuitRequested) != 0);
        Assert.True((state.Flags & ShellScriptFrameFlags.FailureLimitSet) != 0);
        Assert.Equal(new APTR(3400), state.ControlTop);
        Assert.Equal((uint)1, state.LabelCount);
    }

    [Fact]
    public void Frame_codec_rejects_invalid_transition_inputs_and_headers()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR frame = new(3000);
        ShellScriptFrameState initial = new();
        Assert.True(ShellScriptFrameCodec.Initialize(
            ref platform, frame, in initial));

        Assert.False(ShellScriptFrameCodec.TryRecordCondition(
            ref platform, frame, 1, 2));
        Assert.False(ShellScriptFrameCodec.TrySetFailureLimit(
            ref platform, frame, 0));
        Assert.False(ShellScriptFrameCodec.TryRecordControl(
            ref platform, frame, (ShellControlAction)0, 0));

        platform.WriteUInt32(frame, 4, ShellScriptFrameCodec.Version + 1);
        Assert.False(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out _));
        Assert.False(ShellScriptFrameCodec.Initialize(
            ref platform, APTR.Null, in initial));
    }

	[Theory]
	[InlineData(ShellScriptDeferredCommandKind.ConditionalAnd)]
	[InlineData(ShellScriptDeferredCommandKind.OutputConcatenation)]
	public void Deferred_command_frame_state_round_trips_as_a_named_record(
		ShellScriptDeferredCommandKind kind)
	{
		EchoCommandTests.TestShellPlatform platform = new();
		APTR frame = new(3000);
		ShellScriptFrameState initial = new()
		{
			Cli = new APTR(120),
			Flags = ShellScriptFrameFlags.Active,
		};
		Assert.True(ShellScriptFrameCodec.Initialize(
			ref platform, frame, in initial));
		var deferred = new ShellScriptDeferredCommandState
		{
			Kind = kind,
			Text = new ShellScriptTextSlice(
				platform.Store.PutAt(6000, "Echo next"), 9),
			NextLine = 2,
			NextOffset = 32,
		};

		Assert.True(ShellScriptFrameCodec.TrySetDeferredCommand(ref platform,
			frame, in deferred));
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out var state));
		Assert.Equal(kind, state.DeferredCommand.Kind);
		Assert.Equal("Echo next", platform.Store.ReadText(
			state.DeferredCommand.Text.Data,
			state.DeferredCommand.Text.Length));
		Assert.Equal(2u, state.DeferredCommand.NextLine);
		Assert.Equal(32u, state.DeferredCommand.NextOffset);

		Assert.True(ShellScriptFrameCodec.TrySetDeferredCommand(ref platform,
			frame, default));
		Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame,
			out state));
		Assert.Equal(ShellScriptDeferredCommandKind.None,
			state.DeferredCommand.Kind);
	}

    [Fact]
    public void Temporary_path_is_unique_to_the_live_script_frame()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR first = new(3000);
        APTR second = new(4000);
        APTR destination = new(5000);

        Assert.True(ShellScriptTemporaryPath.TryBuild(ref platform, first,
            destination, 32, out var length));
        Assert.Equal(18u, length);
        Assert.Equal("T:Execute.00000BB8", platform.Store.ReadText(destination,
            length));
        Assert.True(ShellScriptTemporaryPath.TryBuild(ref platform, second,
            destination, 32, out var secondLength));
        Assert.Equal("T:Execute.00000FA0", platform.Store.ReadText(destination,
            secondLength));
        Assert.False(ShellScriptTemporaryPath.TryBuild(ref platform, APTR.Null,
            destination, 32, out _));
    }

    [Fact]
    public void Nested_control_record_tracks_else_target_and_parent()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR record = new(3100);
        ShellScriptBlockState initial = new()
        {
            Parent = new APTR(3000),
            Kind = ShellScriptBlockKind.If,
            Flags = ShellScriptBlockFlags.ConditionFalse |
                ShellScriptBlockFlags.Skipping | ShellScriptBlockFlags.Backward,
            StartLine = 4,
            StartOffset = 32,
        };

        Assert.True(ShellScriptControlCodec.Initialize(
            ref platform, record, in initial));
        Assert.True(ShellScriptControlCodec.TrySetTarget(
            ref platform, record, 9, 96));
        Assert.True(ShellScriptControlCodec.TryToggleElse(
            ref platform, record));
        Assert.True(ShellScriptControlCodec.TryRead(
            ref platform, record, out var state));

        Assert.Equal(new APTR(3000), state.Parent);
        Assert.Equal(ShellScriptBlockKind.If, state.Kind);
        Assert.Equal((uint)4, state.StartLine);
        Assert.Equal((uint)32, state.StartOffset);
        Assert.Equal((uint)9, state.TargetLine);
        Assert.Equal((uint)96, state.TargetOffset);
        Assert.True((state.Flags & ShellScriptBlockFlags.Backward) != 0);
        Assert.True((state.Flags & ShellScriptBlockFlags.ElseSeen) != 0);
        Assert.False((state.Flags & ShellScriptBlockFlags.ConditionFalse) != 0);
        Assert.False((state.Flags & ShellScriptBlockFlags.Skipping) != 0);

        Assert.True(ShellScriptControlCodec.TryPop(
            ref platform, record, out var parent));
        Assert.Equal(new APTR(3000), parent);
        Assert.False(ShellScriptControlCodec.TryToggleElse(
            ref platform, record));
    }

    [Fact]
    public void Nested_control_record_rejects_invalid_kind_and_header()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR record = new(3100);
        ShellScriptBlockState invalid = new()
        {
            Kind = (ShellScriptBlockKind)99,
        };

        Assert.False(ShellScriptControlCodec.Initialize(
            ref platform, record, in invalid));
        invalid.Kind = ShellScriptBlockKind.Skip;
        Assert.True(ShellScriptControlCodec.Initialize(
            ref platform, record, in invalid));
        Assert.False(ShellScriptControlCodec.TrySetSkipping(
            ref platform, record, 2));

        platform.WriteUInt32(record, 0, 0);
        Assert.False(ShellScriptControlCodec.TryRead(
            ref platform, record, out _));
    }

    [Fact]
    public void Control_transitions_open_else_and_close_nested_blocks()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(120),
            Flags = ShellScriptFrameFlags.Active,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(
            ref platform, frame, in initial));

        APTR ifRecord = new(3400);
        APTR skipRecord = new(3200);
        Assert.True(ShellScriptControlTransitions.TryOpen(
            ref platform, frame, ifRecord, ShellScriptBlockKind.If,
            3, 20, 1));
        Assert.True(ShellScriptControlTransitions.TryOpen(
            ref platform, frame, skipRecord, ShellScriptBlockKind.Skip,
            4, 30, 0));

        Assert.True(ShellScriptControlTransitions.TryClose(
            ref platform, frame, ShellScriptBlockKind.Skip,
            out var closedSkip));
        Assert.Equal(skipRecord, closedSkip);
        Assert.True(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out var nested));
        Assert.Equal(ifRecord, nested.ControlTop);
        Assert.True((nested.Flags & ShellScriptFrameFlags.ConditionFalse) != 0);
        Assert.True((nested.Flags & ShellScriptFrameFlags.Skipping) != 0);

        Assert.True(ShellScriptControlTransitions.TryElse(
            ref platform, frame));
        Assert.True(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out var afterElse));
        Assert.False((afterElse.Flags & ShellScriptFrameFlags.ConditionFalse) != 0);
        Assert.False((afterElse.Flags & ShellScriptFrameFlags.Skipping) != 0);
        Assert.True((afterElse.Flags & ShellScriptFrameFlags.ElseSeen) != 0);
        Assert.Equal(ShellScriptFrameControl.Else, afterElse.Control);

        Assert.True(ShellScriptControlTransitions.TryClose(
            ref platform, frame, ShellScriptBlockKind.If,
            out var closedIf));
        Assert.Equal(ifRecord, closedIf);
        Assert.True(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out var closed));
        Assert.Equal(APTR.Null, closed.ControlTop);
        Assert.Equal(ShellScriptFrameFlags.Active, closed.Flags);
    }

    [Fact]
    public void False_outer_condition_remains_skipped_through_true_nested_blocks()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR frame = new(3000);
        ShellScriptFrameState initial = new() { Cli = new APTR(120), Flags = ShellScriptFrameFlags.Active };
        Assert.True(ShellScriptFrameCodec.Initialize(ref platform, frame, in initial));
        Assert.True(ShellScriptControlTransitions.TryOpen(ref platform, frame, new APTR(3200), ShellScriptBlockKind.If, 1, 0, 1));
        Assert.True(ShellScriptControlTransitions.TryOpen(ref platform, frame, new APTR(3300), ShellScriptBlockKind.If, 2, 0, 0));
        Assert.True(ShellScriptControlTransitions.TryOpen(ref platform, frame, new APTR(3400), ShellScriptBlockKind.If, 3, 0, 0));
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out var state));
        Assert.True((state.Flags & ShellScriptFrameFlags.Skipping) != 0);
        Assert.True(ShellScriptControlTransitions.TryElse(ref platform, frame));
        Assert.True(ShellScriptControlTransitions.TryClose(ref platform, frame, ShellScriptBlockKind.If, out _));
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out state));
        Assert.True((state.Flags & ShellScriptFrameFlags.Skipping) != 0);
        Assert.True(ShellScriptControlTransitions.TryElse(ref platform, frame));
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out state));
        Assert.True((state.Flags & ShellScriptFrameFlags.Skipping) != 0);
        Assert.True(ShellScriptControlTransitions.TryClose(ref platform, frame, ShellScriptBlockKind.If, out _));
        Assert.True(ShellScriptControlTransitions.TryElse(ref platform, frame));
        Assert.True(ShellScriptFrameCodec.TryRead(ref platform, frame, out state));
        Assert.False((state.Flags & ShellScriptFrameFlags.Skipping) != 0);
    }

    [Fact]
    public void Control_transitions_reject_wrong_terminators_and_duplicate_else()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(120),
            Flags = ShellScriptFrameFlags.Active,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(
            ref platform, frame, in initial));
        APTR record = new(3400);
        Assert.True(ShellScriptControlTransitions.TryOpen(
            ref platform, frame, record, ShellScriptBlockKind.If,
            1, 0, 0));
        Assert.False(ShellScriptControlTransitions.TryClose(
            ref platform, frame, ShellScriptBlockKind.Skip,
            out _));
        Assert.True(ShellScriptControlTransitions.TryElse(
            ref platform, frame));
        Assert.False(ShellScriptControlTransitions.TryElse(
            ref platform, frame));
    }

    [Fact]
    public void Opening_against_a_malformed_parent_is_failure_atomic()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR frame = new(3000);
        ShellScriptFrameState initial = new()
        {
            Cli = new APTR(120),
            Flags = ShellScriptFrameFlags.Active,
        };
        Assert.True(ShellScriptFrameCodec.Initialize(
            ref platform, frame, in initial));

        APTR malformedParent = new(3200);
        Assert.True(ShellScriptFrameCodec.TrySetControlTop(
            ref platform, frame, malformedParent));
        Assert.False(ShellScriptControlTransitions.TryOpen(
            ref platform, frame, new APTR(3100),
            ShellScriptBlockKind.If, 1, 0, 0));
        Assert.True(ShellScriptFrameCodec.TryRead(
            ref platform, frame, out var after));
        Assert.Equal(malformedParent, after.ControlTop);
    }
}

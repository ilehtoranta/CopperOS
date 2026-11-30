using Amiga;
using System;
using System.Runtime.InteropServices;

namespace CopperOS.Shell;

/// <summary>Guest-resident control flags for one bounded script frame.</summary>
[Flags]
public enum ShellScriptFrameFlags : uint
{
    None = 0,
    Active = 1,
    Skipping = 2,
    ConditionFalse = 4,
    ElseSeen = 8,
    QuitRequested = 16,
    EndRequested = 32,
    FailureLimitSet = 64,
    Interactive = 128,
}

/// <summary>Pending control request recorded in a script frame.</summary>
public enum ShellScriptFrameControl : uint
{
    None = 0,
    Else = 1,
    EndIf = 2,
    EndSkip = 3,
    EndCli = 4,
    EndShell = 5,
    Quit = 6,
}

/// <summary>Persisted phase of one interactive prompt expansion.</summary>
public enum ShellScriptPromptExpansionPhase : uint
{
	None = 0,
	Expanding = 1,
	WaitingCommand = 2,
	ReadingCapture = 3,
}

/// <summary>
/// Fixed-layout resumable prompt state. The cursor and capture handle are
/// named values so callers do not depend on the DOS frame's byte offsets.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 20)]
public struct ShellScriptPromptExpansionState
{
	public ShellScriptPromptExpansionPhase Phase;
	public ShellScriptPromptCursor Cursor;
	public uint TemplateLength;
	public BPTR CaptureInput;
	public uint CapturePathLength;
}

/// <summary>Kind of deferred command text owned by a script frame.</summary>
public enum ShellScriptDeferredCommandKind : uint
{
	None = 0,
	ConditionalAnd = 1,
	OutputConcatenation = 2,
	CommandExpansion = 3,
	ExpandedLine = 4,
}

/// <summary>
/// Fixed-width continuation for the right-hand side of a Shell <c>&amp;&amp;</c>
/// or <c>||</c> command. The text remains in runner-owned workspace memory
/// until it is consumed; its physical input cursor is committed only when the
/// chain ends.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 20)]
public struct ShellScriptDeferredCommandState
{
	public ShellScriptDeferredCommandKind Kind;
	public ShellScriptTextSlice Text;
	public uint NextLine;
	public uint NextOffset;
}

/// <summary>
/// Fixed-width state for one active Shell script frame.
///
/// The structure contains only guest pointers, handles, integers, and flags.
/// Native code copies this payload directly into the big-endian frame record.
/// Keep its layout in sync with the portable codec.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2, Size = 144)]
public struct ShellScriptFrameState
{
    public APTR Parent;
    public APTR Cli;
    public BPTR Input;
    public BPTR Output;
    public BPTR Error;
    public BPTR CurrentDirectory;
    public uint CurrentLine;
    public uint CurrentOffset;
    public uint FailureLimit;
    public int LastResult;
    public int QuitResult;
    public uint Condition;
    public ShellScriptFrameControl Control;
    public ShellScriptFrameFlags Flags;
    public uint LabelCount;
    public APTR ControlTop;
    public APTR InputState;
    public APTR LabelTop;
    public APTR SignalState;
	public APTR PendingCommand;
	public uint PendingNextLine;
	public uint PendingNextOffset;
	/// <summary>Raw Execute tail owned by the persistent runner.</summary>
	public APTR ScriptArguments;
	public uint ScriptArgumentLength;
	/// <summary>Runner-owned storage for a decoded .KEY template.</summary>
	public APTR ScriptKeyTemplate;
	public uint ScriptKeyTemplateLength;
	/// <summary>Resumable state for MorphOS prompt command substitutions.</summary>
	public ShellScriptPromptExpansionState PromptExpansion;
	/// <summary>Unconsumed right-hand command in a compound script line.</summary>
	public ShellScriptDeferredCommandState DeferredCommand;
}

/// <summary>
/// Encodes and updates a script frame in caller-supplied guest memory.
/// </summary>
public static class ShellScriptFrameCodec
{
#if COPPEROS_NATIVE_SHELL
    [StructLayout(LayoutKind.Sequential, Pack = 2, Size = (int)Size)]
    private struct FrameRecord
    {
        public uint Magic;
        public uint Version;
        public ShellScriptFrameState State;
    }

    private static unsafe FrameRecord* GetRecord(APTR frame) => (FrameRecord*)frame.Raw;
#endif

    private const int InputOffset = 16;
    private const int DirectoryOffset = 28;
    private const int CurrentLineOffset = 32;
    private const int CurrentOffsetField = 36;
    private const int FailureLimitOffset = 40;
    private const int LastResultOffset = 44;
    private const int QuitResultOffset = 48;
    private const int ConditionOffset = 52;
    private const int ControlOffset = 56;
    private const int FlagsOffset = 60;
    private const int LabelCountOffset = 64;
    private const int ControlTopOffset = 68;
    private const int InputStateOffset = 72;
    private const int LabelTopOffset = 76;
    private const int SignalStateOffset = 80;
    private const int PendingCommandOffset = 84;
    private const int PendingNextLineOffset = 88;
    private const int PendingNextOffsetField = 92;
    private const int ScriptKeyTemplateOffset = 104;
    private const int ScriptKeyTemplateLengthOffset = 108;
    private const int PromptExpansionOffset = 112;
    private const int DeferredCommandOffset = 132;

    internal static ShellScriptFrameFlags ReadFlags<TMemory>(ref TMemory memory, APTR frame)
        where TMemory : struct, IAmigaGuestMemory =>
        (ShellScriptFrameFlags)memory.ReadUInt32(frame, FlagsOffset);

    public const uint Magic = 0x5343_4652;
	public const uint Version = 5;
	public const uint Size = 152;
	public const uint DefaultFailureLimit = 10;

    public static unsafe bool Initialize<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        in ShellScriptFrameState initial)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (frame.IsNull || !platform.IsMapped(frame, Size))
            return false;
#if COPPEROS_NATIVE_SHELL
        var record = GetRecord(frame);
        fixed (ShellScriptFrameState* source = &initial)
            global::Amiga.Exec.CopyMem(APTR.FromPointer((uint)source),
                APTR.FromPointer((uint)&record->State), (uint)sizeof(ShellScriptFrameState));
        record->Version = Version;
        record->Magic = Magic;
#else
        platform.Clear(frame, Size);
        platform.WriteUInt32(frame, 0, Magic);
        platform.WriteUInt32(frame, 4, Version);
        WriteState(ref platform, frame, in initial);
#endif
        return true;
    }

    public static unsafe bool TryRead<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        out ShellScriptFrameState state)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!HasHeader(ref platform, frame))
        {
            state = default;
            return false;
        }
#if COPPEROS_NATIVE_SHELL
        var record = GetRecord(frame);
        fixed (ShellScriptFrameState* destination = &state)
            global::Amiga.Exec.CopyMem(APTR.FromPointer((uint)&record->State),
                APTR.FromPointer((uint)destination), (uint)sizeof(ShellScriptFrameState));
        return ValidPromptExpansion(in state.PromptExpansion) &&
            ValidDeferredCommand(ref platform, in state.DeferredCommand);
#else
        state = default;
        state.Parent = APTR.FromPointer(platform.ReadUInt32(frame, 8));
        state.Cli = APTR.FromPointer(platform.ReadUInt32(frame, 12));
        state.Input = BPTR.FromRaw(platform.ReadUInt32(frame, InputOffset));
        state.Output = BPTR.FromRaw(platform.ReadUInt32(frame, 20));
        state.Error = BPTR.FromRaw(platform.ReadUInt32(frame, 24));
        state.CurrentDirectory = BPTR.FromRaw(
            platform.ReadUInt32(frame, DirectoryOffset));
        state.CurrentLine = platform.ReadUInt32(frame, CurrentLineOffset);
        state.CurrentOffset = platform.ReadUInt32(frame, CurrentOffsetField);
        state.FailureLimit = platform.ReadUInt32(frame, FailureLimitOffset);
        state.LastResult = unchecked((int)platform.ReadUInt32(frame, LastResultOffset));
        state.QuitResult = unchecked((int)platform.ReadUInt32(frame, QuitResultOffset));
        state.Condition = platform.ReadUInt32(frame, ConditionOffset);
        state.Control = (ShellScriptFrameControl)platform.ReadUInt32(frame, ControlOffset);
        state.Flags = ReadFlags(ref platform, frame);
        state.LabelCount = platform.ReadUInt32(frame, LabelCountOffset);
        state.ControlTop = APTR.FromPointer(platform.ReadUInt32(frame, ControlTopOffset));
        state.InputState = APTR.FromPointer(platform.ReadUInt32(frame, InputStateOffset));
        state.LabelTop = APTR.FromPointer(platform.ReadUInt32(frame, LabelTopOffset));
        state.SignalState = APTR.FromPointer(platform.ReadUInt32(frame, SignalStateOffset));
		state.PendingCommand = APTR.FromPointer(platform.ReadUInt32(frame, PendingCommandOffset));
		state.PendingNextLine = platform.ReadUInt32(frame, PendingNextLineOffset);
		state.PendingNextOffset = platform.ReadUInt32(frame, PendingNextOffsetField);
		state.ScriptArguments = APTR.FromPointer(platform.ReadUInt32(frame, 96));
		state.ScriptArgumentLength = platform.ReadUInt32(frame, 100);
		state.ScriptKeyTemplate = APTR.FromPointer(platform.ReadUInt32(frame, ScriptKeyTemplateOffset));
		state.ScriptKeyTemplateLength = platform.ReadUInt32(frame, ScriptKeyTemplateLengthOffset);
		return TryReadContinuations(ref platform, frame, out state.PromptExpansion, out state.DeferredCommand);
#endif
    }

    private static unsafe bool HasHeader<TPlatform>(ref TPlatform platform, APTR frame)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (frame.IsNull || !platform.IsMapped(frame, Size)) return false;
#if COPPEROS_NATIVE_SHELL
        var record = GetRecord(frame);
        return record->Magic == Magic && record->Version == Version;
#else
        return platform.ReadUInt32(frame, 0) == Magic && platform.ReadUInt32(frame, 4) == Version;
#endif
    }

    private static unsafe bool ValidateFrame<TPlatform>(ref TPlatform platform, APTR frame)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!HasHeader(ref platform, frame)) return false;
#if COPPEROS_NATIVE_SHELL
        var record = GetRecord(frame);
        return ValidPromptExpansion(in record->State.PromptExpansion) &&
            ValidDeferredCommand(ref platform, in record->State.DeferredCommand);
#else
        return TryReadContinuations(ref platform, frame, out _, out _);
#endif
    }

#if !COPPEROS_NATIVE_SHELL
    private static bool TryReadContinuations<TPlatform>(ref TPlatform platform, APTR frame,
        out ShellScriptPromptExpansionState prompt, out ShellScriptDeferredCommandState deferred)
        where TPlatform : struct, IAmigaGuestMemory
    {
        prompt.Phase = (ShellScriptPromptExpansionPhase)platform.ReadUInt32(frame, PromptExpansionOffset);
        prompt.Cursor.Position = platform.ReadUInt32(frame, PromptExpansionOffset + 4);
        prompt.TemplateLength = platform.ReadUInt32(frame, PromptExpansionOffset + 8);
        prompt.CaptureInput = BPTR.FromRaw(platform.ReadUInt32(frame, PromptExpansionOffset + 12));
        prompt.CapturePathLength = platform.ReadUInt32(frame, PromptExpansionOffset + 16);
        deferred.Kind = (ShellScriptDeferredCommandKind)platform.ReadUInt32(frame, DeferredCommandOffset);
        deferred.Text.Data = APTR.FromPointer(platform.ReadUInt32(frame, DeferredCommandOffset + 4));
        deferred.Text.Length = platform.ReadUInt32(frame, DeferredCommandOffset + 8);
        deferred.NextLine = platform.ReadUInt32(frame, DeferredCommandOffset + 12);
        deferred.NextOffset = platform.ReadUInt32(frame, DeferredCommandOffset + 16);
        return ValidPromptExpansion(in prompt) && ValidDeferredCommand(ref platform, in deferred);
    }
#endif

    /// <summary>Reads only the control-chain head for freestanding callers.</summary>
    public static bool TryReadControlTop<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        out uint controlTopRaw)
        where TPlatform : struct, IAmigaGuestMemory
    {
        controlTopRaw = 0;
        if (!HasHeader(ref platform, frame))
            return false;
        controlTopRaw = platform.ReadUInt32(frame, ControlTopOffset);
        return true;
    }

    public static bool TryRecordResult<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        int result)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidateFrame(ref platform, frame)) return false;
        platform.WriteUInt32(frame, LastResultOffset, unchecked((uint)result));
        return true;
    }

    public static bool TryRecordCondition<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        uint condition,
        uint conditionFalse)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (conditionFalse > 1 || !ValidateFrame(ref platform, frame))
            return false;
        const ShellScriptFrameFlags mask = ShellScriptFrameFlags.ConditionFalse | ShellScriptFrameFlags.Skipping;
        var flags = ReadFlags(ref platform, frame);
        platform.WriteUInt32(frame, ConditionOffset, condition);
        platform.WriteUInt32(frame, FlagsOffset, (uint)(conditionFalse != 0 ? flags | mask : flags & ~mask));
        return true;
    }

    /// <summary>Refreshes the current process's borrowed directory lock.</summary>
    public static bool TrySetCurrentDirectory<TPlatform>(ref TPlatform platform,
        APTR frame, BPTR directory) where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidateFrame(ref platform, frame)) return false;
        platform.WriteUInt32(frame, DirectoryOffset, directory.Raw);
        return true;
    }

    /// <summary>Updates the condition value without changing branch flags.</summary>
    public static bool TrySetCondition<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        uint condition)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (condition == 0 || !ValidateFrame(ref platform, frame))
            return false;
        platform.WriteUInt32(frame, ConditionOffset, condition);
        return true;
    }

    public static bool TryRecordControl<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        ShellControlAction action,
        int returnCode)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (action is < ShellControlAction.Else or > ShellControlAction.Quit ||
            !ValidateFrame(ref platform, frame))
            return false;
        var flags = ReadFlags(ref platform, frame);
        if (action == ShellControlAction.Else)
            flags |= ShellScriptFrameFlags.ElseSeen;
        if (action == ShellControlAction.Quit)
        {
            flags |= ShellScriptFrameFlags.QuitRequested;
            platform.WriteUInt32(frame, QuitResultOffset, unchecked((uint)returnCode));
        }
        if (action is ShellControlAction.EndCli or ShellControlAction.EndShell)
            flags |= ShellScriptFrameFlags.EndRequested;
        platform.WriteUInt32(frame, ControlOffset, (uint)action);
        platform.WriteUInt32(frame, FlagsOffset, (uint)flags);
        return true;
    }

    public static bool TrySetFailureLimit<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        uint failureLimit)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (failureLimit == 0 || !ValidateFrame(ref platform, frame))
            return false;
        platform.WriteUInt32(frame, FailureLimitOffset, failureLimit);
        platform.WriteUInt32(frame, FlagsOffset,
            (uint)(ReadFlags(ref platform, frame) | ShellScriptFrameFlags.FailureLimitSet));
        return true;
    }

    public static bool TryAdvance<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        uint line,
        uint offset)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidateFrame(ref platform, frame)) return false;
        platform.WriteUInt32(frame, CurrentLineOffset, line);
        platform.WriteUInt32(frame, CurrentOffsetField, offset);
        return true;
    }

    /// <summary>
    /// Switches a frame to a prebuilt Execute work-file reader. Buffered input
    /// records cannot be retargeted safely and must be released first.
    /// </summary>
    public static bool TryReplaceInput<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        BPTR input)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (input.IsNull || !ValidateFrame(ref platform, frame) ||
            platform.ReadUInt32(frame, InputStateOffset) != 0)
            return false;
        platform.WriteUInt32(frame, InputOffset, input.Raw);
        platform.WriteUInt32(frame, CurrentLineOffset, 1);
        platform.WriteUInt32(frame, CurrentOffsetField, 0);
        return true;
    }

    public static bool TrySetInteractiveMode<TPlatform>(ref TPlatform platform,
        APTR frame, bool interactive) where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidateFrame(ref platform, frame)) return false;
        var flags = ReadFlags(ref platform, frame);
        platform.WriteUInt32(frame, FlagsOffset,
            (uint)(interactive ? flags | ShellScriptFrameFlags.Interactive : flags & ~ShellScriptFrameFlags.Interactive));
        return true;
    }

    public static bool TrySetControlTop<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        APTR controlTop)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidateFrame(ref platform, frame)) return false;
        platform.WriteUInt32(frame, ControlTopOffset, controlTop.Raw);
        return true;
    }

    /// <summary>Scalar control-head update for the freestanding path.</summary>
    public static bool TrySetControlTopRaw<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        uint controlTopRaw)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!HasHeader(ref platform, frame)) return false;
        platform.WriteUInt32(frame, ControlTopOffset, controlTopRaw);
        return true;
    }

    public static bool TrySetInputState<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        APTR inputState)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidateFrame(ref platform, frame)) return false;
        platform.WriteUInt32(frame, InputStateOffset, inputState.Raw);
        return true;
    }

    /// <summary>Publishes the runner-owned template for one Execute .KEY line.</summary>
    public static bool TrySetScriptKeyTemplate<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        APTR template,
        uint templateLength)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidateFrame(ref platform, frame) ||
            template.IsNull || templateLength == 0 ||
            templateLength >= 4096 ||
            template.Raw > uint.MaxValue - templateLength ||
            !platform.IsMapped(template, templateLength + 1))
            return false;
        platform.WriteUInt32(frame, ScriptKeyTemplateOffset, template.Raw);
        platform.WriteUInt32(frame, ScriptKeyTemplateLengthOffset, templateLength);
        return true;
    }

	/// <summary>Publishes a typed interactive-prompt continuation snapshot.</summary>
	public static bool TrySetPromptExpansion<TPlatform>(
		ref TPlatform platform,
		APTR frame,
		in ShellScriptPromptExpansionState expansion)
		where TPlatform : struct, IAmigaGuestMemory
	{
		if (!ValidPromptExpansion(in expansion) ||
			!ValidateFrame(ref platform, frame))
			return false;
		WritePromptExpansion(ref platform, frame, in expansion);
		return true;
	}

    public static bool TrySetLabelTop<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        APTR labelTop)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidateFrame(ref platform, frame)) return false;
        platform.WriteUInt32(frame, LabelTopOffset, labelTop.Raw);
        return true;
    }

    public static bool TrySetSignalState<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        APTR signalState)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidateFrame(ref platform, frame)) return false;
        platform.WriteUInt32(frame, SignalStateOffset, signalState.Raw);
        return true;
    }

    /// <summary>Publishes or clears the external-command continuation.</summary>
    public static bool TrySetPendingCommand<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        APTR continuation,
        uint nextLine,
        uint nextOffset)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (continuation.IsNotNull && nextLine == 0)
            return false;
        if (!ValidateFrame(ref platform, frame)) return false;
        platform.WriteUInt32(frame, PendingCommandOffset, continuation.Raw);
        platform.WriteUInt32(frame, PendingNextLineOffset, continuation.IsNull ? 0 : nextLine);
        platform.WriteUInt32(frame, PendingNextOffsetField, continuation.IsNull ? 0 : nextOffset);
        return true;
    }

	/// <summary>Stores or clears one deferred compound command.</summary>
	public static bool TrySetDeferredCommand<TPlatform>(
		ref TPlatform platform,
		APTR frame,
		in ShellScriptDeferredCommandState deferred)
		where TPlatform : struct, IAmigaGuestMemory
	{
		if (!ValidDeferredCommand(ref platform, in deferred) ||
			!ValidateFrame(ref platform, frame))
			return false;
		WriteDeferredCommand(ref platform, frame, in deferred);
		return true;
	}

    public static bool TryApplySignal<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        ShellScriptSignalFlags signal,
        int result)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidSignal(signal) ||
            !ValidateFrame(ref platform, frame))
            return false;
        var flags = ReadFlags(ref platform, frame);
        platform.WriteUInt32(frame, LastResultOffset, unchecked((uint)result));
        if ((signal & ShellScriptSignalFlags.Terminated) != 0)
        {
            flags &= ~ShellScriptFrameFlags.Active;
            flags |= ShellScriptFrameFlags.EndRequested;
        }
        else if ((signal & (ShellScriptSignalFlags.Break |
                ShellScriptSignalFlags.CtrlC)) != 0)
        {
            flags |= ShellScriptFrameFlags.QuitRequested;
            platform.WriteUInt32(frame, QuitResultOffset, unchecked((uint)result));
        }
        else if ((signal & ShellScriptSignalFlags.CtrlD) != 0)
        {
            flags |= ShellScriptFrameFlags.EndRequested;
        }
        platform.WriteUInt32(frame, FlagsOffset, (uint)flags);
        return true;
    }

    public static bool TrySetBranchState<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        uint conditionFalse,
        uint skipping,
        uint elseSeen)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (conditionFalse > 1 || skipping > 1 || elseSeen > 1 ||
            !ValidateFrame(ref platform, frame))
            return false;
        WriteBranchFlags(ref platform, frame, conditionFalse, skipping, elseSeen);
        return true;
    }

    /// <summary>Scalar branch-flag update for the freestanding path.</summary>
    public static bool TrySetBranchStateRaw<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        uint conditionFalse,
        uint skipping,
        uint elseSeen)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (conditionFalse > 1 || skipping > 1 || elseSeen > 1 ||
            !HasHeader(ref platform, frame))
            return false;
        WriteBranchFlags(ref platform, frame, conditionFalse, skipping, elseSeen);
        return true;
    }

    private static void WriteBranchFlags<TPlatform>(ref TPlatform platform, APTR frame,
        uint conditionFalse, uint skipping, uint elseSeen) where TPlatform : struct, IAmigaGuestMemory
    {
        var flags = ReadFlags(ref platform, frame);
        var branchFlags = ShellScriptFrameFlags.ConditionFalse |
            ShellScriptFrameFlags.Skipping | ShellScriptFrameFlags.ElseSeen;
        flags &= ~branchFlags;
        if (conditionFalse != 0) flags |= ShellScriptFrameFlags.ConditionFalse;
        if (skipping != 0) flags |= ShellScriptFrameFlags.Skipping;
        if (elseSeen != 0) flags |= ShellScriptFrameFlags.ElseSeen;
        platform.WriteUInt32(frame, FlagsOffset, (uint)flags);
    }

    public static bool TryIncrementLabelCount<TPlatform>(
        ref TPlatform platform,
        APTR frame)
        where TPlatform : struct, IAmigaGuestMemory
    {
        if (!ValidateFrame(ref platform, frame)) return false;
        var count = platform.ReadUInt32(frame, LabelCountOffset);
        if (count == uint.MaxValue) return false;
        platform.WriteUInt32(frame, LabelCountOffset, count + 1);
        return true;
    }

#if !COPPEROS_NATIVE_SHELL
    private static void WriteState<TPlatform>(
        ref TPlatform platform,
        APTR frame,
        in ShellScriptFrameState state)
        where TPlatform : struct, IAmigaGuestMemory
    {
        platform.WriteUInt32(frame, 8, state.Parent.Raw);
        platform.WriteUInt32(frame, 12, state.Cli.Raw);
        platform.WriteUInt32(frame, InputOffset, state.Input.Raw);
        platform.WriteUInt32(frame, 20, state.Output.Raw);
        platform.WriteUInt32(frame, 24, state.Error.Raw);
        platform.WriteUInt32(frame, DirectoryOffset, state.CurrentDirectory.Raw);
        platform.WriteUInt32(frame, CurrentLineOffset, state.CurrentLine);
        platform.WriteUInt32(frame, CurrentOffsetField, state.CurrentOffset);
        platform.WriteUInt32(frame, FailureLimitOffset, state.FailureLimit);
        platform.WriteUInt32(frame, LastResultOffset, unchecked((uint)state.LastResult));
        platform.WriteUInt32(frame, QuitResultOffset, unchecked((uint)state.QuitResult));
        platform.WriteUInt32(frame, ConditionOffset, state.Condition);
        platform.WriteUInt32(frame, ControlOffset, (uint)state.Control);
        platform.WriteUInt32(frame, FlagsOffset, (uint)state.Flags);
        platform.WriteUInt32(frame, LabelCountOffset, state.LabelCount);
        platform.WriteUInt32(frame, ControlTopOffset, state.ControlTop.Raw);
        platform.WriteUInt32(frame, InputStateOffset, state.InputState.Raw);
        platform.WriteUInt32(frame, LabelTopOffset, state.LabelTop.Raw);
        platform.WriteUInt32(frame, SignalStateOffset, state.SignalState.Raw);
		platform.WriteUInt32(frame, PendingCommandOffset, state.PendingCommand.Raw);
		platform.WriteUInt32(frame, PendingNextLineOffset, state.PendingNextLine);
		platform.WriteUInt32(frame, PendingNextOffsetField, state.PendingNextOffset);
		platform.WriteUInt32(frame, 96, state.ScriptArguments.Raw);
		platform.WriteUInt32(frame, 100, state.ScriptArgumentLength);
		platform.WriteUInt32(frame, ScriptKeyTemplateOffset, state.ScriptKeyTemplate.Raw);
		platform.WriteUInt32(frame, ScriptKeyTemplateLengthOffset, state.ScriptKeyTemplateLength);
        WritePromptExpansion(ref platform, frame, in state.PromptExpansion);
        WriteDeferredCommand(ref platform, frame, in state.DeferredCommand);
    }
#endif

    private static unsafe void WritePromptExpansion<TPlatform>(ref TPlatform platform, APTR frame,
        in ShellScriptPromptExpansionState prompt) where TPlatform : struct, IAmigaGuestMemory
    {
#if COPPEROS_NATIVE_SHELL
        GetRecord(frame)->State.PromptExpansion = prompt;
#else
        platform.WriteUInt32(frame, PromptExpansionOffset, (uint)prompt.Phase);
        platform.WriteUInt32(frame, PromptExpansionOffset + 4, prompt.Cursor.Position);
        platform.WriteUInt32(frame, PromptExpansionOffset + 8, prompt.TemplateLength);
        platform.WriteUInt32(frame, PromptExpansionOffset + 12, prompt.CaptureInput.Raw);
        platform.WriteUInt32(frame, PromptExpansionOffset + 16, prompt.CapturePathLength);
#endif
    }

    private static unsafe void WriteDeferredCommand<TPlatform>(ref TPlatform platform, APTR frame,
        in ShellScriptDeferredCommandState deferred) where TPlatform : struct, IAmigaGuestMemory
    {
#if COPPEROS_NATIVE_SHELL
        GetRecord(frame)->State.DeferredCommand = deferred;
#else
        platform.WriteUInt32(frame, DeferredCommandOffset, (uint)deferred.Kind);
        platform.WriteUInt32(frame, DeferredCommandOffset + 4, deferred.Text.Data.Raw);
        platform.WriteUInt32(frame, DeferredCommandOffset + 8, deferred.Text.Length);
        platform.WriteUInt32(frame, DeferredCommandOffset + 12, deferred.NextLine);
        platform.WriteUInt32(frame, DeferredCommandOffset + 16, deferred.NextOffset);
#endif
    }

	private static bool ValidDeferredCommand<TPlatform>(
		ref TPlatform platform,
		in ShellScriptDeferredCommandState deferred)
		where TPlatform : struct, IAmigaGuestMemory
	{
		if (deferred.Kind == ShellScriptDeferredCommandKind.None)
			return deferred.Text.Data.IsNull && deferred.Text.Length == 0 &&
				deferred.NextLine == 0 && deferred.NextOffset == 0;
		if ((deferred.Kind < ShellScriptDeferredCommandKind.ConditionalAnd ||
			deferred.Kind > ShellScriptDeferredCommandKind.ExpandedLine) ||
			deferred.Text.Data.IsNull || (deferred.Text.Length == 0 &&
			 deferred.Kind != ShellScriptDeferredCommandKind.ExpandedLine) ||
			deferred.Text.Length > ShellTextParser.MaximumSourceLength ||
			deferred.Text.Data.Raw > uint.MaxValue - deferred.Text.Length ||
			deferred.NextLine == 0)
			return false;
		return platform.IsMapped(deferred.Text.Data, deferred.Text.Length);
	}

    private static bool ValidSignal(ShellScriptSignalFlags signal) =>
        ((uint)signal & ~(uint)(ShellScriptSignalFlags.Break |
            ShellScriptSignalFlags.CtrlC |
            ShellScriptSignalFlags.CtrlD |
            ShellScriptSignalFlags.Terminated)) == 0 && signal != 0;

	private static bool ValidPromptExpansion(
		in ShellScriptPromptExpansionState expansion)
	{
		if ((uint)expansion.Phase >
			(uint)ShellScriptPromptExpansionPhase.ReadingCapture ||
			expansion.TemplateLength >
				ShellTextParser.MaximumSourceLength ||
			expansion.Cursor.Position > expansion.TemplateLength)
			return false;
		if (expansion.Phase == ShellScriptPromptExpansionPhase.None)
			return expansion.Cursor.Position == 0 &&
				expansion.TemplateLength == 0 &&
				expansion.CaptureInput.IsNull &&
				expansion.CapturePathLength == 0;
		if (expansion.Phase == ShellScriptPromptExpansionPhase.Expanding)
			return expansion.CaptureInput.IsNull &&
				expansion.CapturePathLength == 0;
		if (expansion.Phase == ShellScriptPromptExpansionPhase.WaitingCommand)
			return expansion.CaptureInput.IsNull &&
				expansion.CapturePathLength != 0;
		return expansion.CapturePathLength != 0;
	}

}

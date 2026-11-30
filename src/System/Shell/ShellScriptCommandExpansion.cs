using Amiga;
using System.Runtime.InteropServices;

namespace CopperOS.Shell;

public static partial class ShellScriptEngine
{
    private const uint CommandExpansionHeaderSize = 4;

#if COPPEROS_NATIVE_SHELL
    // Both positions fit in the runner's 4096-byte line workspace. The
    // template still starts immediately after this four-byte header.
    [StructLayout(LayoutKind.Sequential, Pack = 2, Size = (int)CommandExpansionHeaderSize)]
    private struct CommandExpansionHeader
    {
        public ushort Length;
        public ushort CaptureStart;
    }

    private static unsafe CommandExpansionHeader* CommandExpansionAt(APTR address) =>
        (CommandExpansionHeader*)address.Raw;
#endif

    private static bool HasCommandSubstitution<TPlatform>(ref TPlatform platform,
        APTR text, uint length) where TPlatform : struct, IShellPlatform
    {
        uint quoted = 0;
        for (uint i = 0; i < length; i++)
        {
            var ch = platform.ReadUInt8(text, (int)i);
            if (ch == (byte)'*') { i++; continue; }
            if (ch == (byte)'"') quoted ^= 1;
            if (ch == (byte)';' && quoted == 0) return false;
            if (ch == (byte)'`') return true;
        }
        return false;
    }

    private static unsafe bool StartCommandExpansion<TPlatform>(ref TPlatform platform,
        APTR frame, APTR cli, in ShellScriptStepWorkspace workspace, uint length,
        uint nextLine, uint nextOffset)
        where TPlatform : struct, IShellPlatform, IShellScriptPlatform
    {
        var templateBuffer = workspace.PromptTemplate;
        var templateCapacity = workspace.PromptTemplateCapacity;
        if (templateBuffer.IsNull && !platform.TryEnsureScriptPromptTemplate(cli, out templateBuffer, out templateCapacity)) return false;
        uint quoted = 0, inCommand = 0;
        for (uint i = 0; i < length; i++)
        {
            var ch = platform.ReadUInt8(workspace.Line, (int)i);
            if (ch == (byte)'*') { i++; continue; }
            if (ch == (byte)'`') inCommand ^= 1;
            if (ch == (byte)'"' && inCommand == 0) quoted ^= 1;
            if (ch == (byte)';' && quoted == 0 && inCommand == 0) { length = i; break; }
        }
        // Check the whole template before publishing an expansion that can execute commands.
        if (inCommand != 0 || templateBuffer.IsNull || templateCapacity <= CommandExpansionHeaderSize ||
            length >= templateCapacity - CommandExpansionHeaderSize ||
            !platform.IsMapped(templateBuffer, templateCapacity))
            return false;
        var templateText = APTR.FromPointer(templateBuffer.Raw + CommandExpansionHeaderSize);
        platform.Copy(workspace.Line, templateText, length);
        platform.WriteUInt8(templateText, (int)length, 0);
        var deferred = new ShellScriptDeferredCommandState
        {
            Kind = ShellScriptDeferredCommandKind.CommandExpansion,
            Text = new ShellScriptTextSlice(templateText, length),
            NextLine = nextLine, NextOffset = nextOffset,
        };
        var expansion = new ShellScriptPromptExpansionState
        {
            Phase = ShellScriptPromptExpansionPhase.Expanding,
            TemplateLength = length,
        };
        if (!ShellScriptFrameCodec.TrySetDeferredCommand(ref platform, frame, in deferred) ||
            !ShellScriptFrameCodec.TrySetPromptExpansion(ref platform, frame, in expansion))
            return false;
        platform.WriteUInt8(workspace.Line, 0, 0);
#if COPPEROS_NATIVE_SHELL
        *CommandExpansionAt(templateBuffer) = default;
#else
        platform.WriteUInt32(templateBuffer, 0, 0);
#endif
        return true;
    }

    private static ShellScriptStepStatus StepCommandExpansion<TPlatform>(ref TPlatform platform,
        APTR frame, in ShellScriptFrameState state, in ShellScriptStepWorkspace suppliedWorkspace,
        out ShellScriptStepResult step)
        where TPlatform : struct, IShellPlatform, IShellScriptPlatform
    {
        var workspace = suppliedWorkspace;
        if (workspace.PromptTemplate.IsNull)
        {
            if (!platform.TryEnsureScriptPromptTemplate(state.Cli, out var buffer, out var capacity))
            {
                step = MakeStep(ShellScriptStepStatus.PlatformFailure, ShellInternalCommand.Unknown,
                    (int)ShellCommandResult.Error, state.CurrentLine, state.CurrentOffset, 0);
                return step.Status;
            }
            workspace.PromptTemplate = buffer; workspace.PromptTemplateCapacity = capacity;
        }
        var expansion = state.PromptExpansion;
        var command = ShellInternalCommand.Unknown;
        var result = state.LastResult;
        var progress = ShellScriptPromptProgress.Failed;
        if (expansion.Phase == ShellScriptPromptExpansionPhase.ReadingCapture)
            progress = ReadPromptCapture(ref platform, frame, in state, in workspace, ref expansion, out result);
        else if (expansion.Phase == ShellScriptPromptExpansionPhase.Expanding)
        {
            var template = new ShellScriptPromptTemplate
            { Text = state.DeferredCommand.Text.Data, Length = expansion.TemplateLength };
            var cursor = expansion.Cursor;
            if (ShellScriptPromptParser.TryNextCommand(ref platform, in template, in cursor, out var segment))
            {
                if (segment.Kind == ShellScriptPromptSegmentKind.End)
                {
                    if (CommandBufferLength(ref platform, in workspace, out var length))
                    {
                        var deferred = state.DeferredCommand;
                        deferred.Kind = ShellScriptDeferredCommandKind.ExpandedLine;
                        deferred.Text = new ShellScriptTextSlice(workspace.Line, length);
                        if (ShellScriptFrameCodec.TrySetDeferredCommand(ref platform, frame, in deferred) &&
                            ShellScriptFrameCodec.TrySetPromptExpansion(ref platform, frame, default))
                            progress = ShellScriptPromptProgress.Ready;
                    }
                }
                else if (segment.Kind == ShellScriptPromptSegmentKind.Literal)
                {
                    if (AppendCommandText(ref platform, in workspace, segment.Text, segment.Length, 0))
                    {
                        expansion.Cursor = segment.Next;
                        if (ShellScriptFrameCodec.TrySetPromptExpansion(ref platform, frame, in expansion))
                            progress = ShellScriptPromptProgress.Continue;
                    }
                }
                else if (CommandBufferLength(ref platform, in workspace, out var length))
                {
                    RememberCaptureStart(ref platform, in workspace, length);
                    progress = ExecutePromptCommand(ref platform, frame, in state, in workspace,
                        in segment, ref expansion, out command, out result);
                }
            }
        }
        var status = progress == ShellScriptPromptProgress.Failed ? ShellScriptStepStatus.PlatformFailure :
            progress == ShellScriptPromptProgress.Waiting ? ShellScriptStepStatus.Waiting : ShellScriptStepStatus.Empty;
        if (progress == ShellScriptPromptProgress.Failed) result = (int)ShellCommandResult.Error;
        step = MakeStep(status, command, result, state.CurrentLine, state.CurrentOffset, 0);
        return status;
    }

    private static unsafe bool CommandBufferLength<TPlatform>(ref TPlatform platform,
        in ShellScriptStepWorkspace workspace, out uint length)
        where TPlatform : struct, IShellPlatform
    {
#if COPPEROS_NATIVE_SHELL
        length = CommandExpansionAt(workspace.PromptTemplate)->Length;
#else
        if (workspace.LineCapacity > (uint)ushort.MaxValue + 1)
        {
            length = 0;
            while (length < workspace.LineCapacity && platform.ReadUInt8(workspace.Line, (int)length) != 0)
                length++;
        }
        else
        {
            length = platform.ReadUInt16(workspace.PromptTemplate, 0);
        }
#endif
        return length < workspace.LineCapacity;
    }

    private static unsafe void RememberCaptureStart<TPlatform>(ref TPlatform platform,
        in ShellScriptStepWorkspace workspace, uint length) where TPlatform : struct, IShellPlatform
    {
#if COPPEROS_NATIVE_SHELL
        CommandExpansionAt(workspace.PromptTemplate)->CaptureStart = (ushort)length;
#else
        if (workspace.LineCapacity > (uint)ushort.MaxValue + 1)
            platform.WriteUInt32(workspace.PromptTemplate, 0, length);
        else
            platform.WriteUInt16(workspace.PromptTemplate, 2, (ushort)length);
#endif
    }

    private static unsafe void FinishCommandText<TPlatform>(ref TPlatform platform,
        in ShellScriptStepWorkspace workspace, uint length) where TPlatform : struct, IShellPlatform
    {
        platform.WriteUInt8(workspace.Line, (int)length, 0);
#if COPPEROS_NATIVE_SHELL
        CommandExpansionAt(workspace.PromptTemplate)->Length = (ushort)length;
#else
        if (workspace.LineCapacity <= (uint)ushort.MaxValue + 1)
            platform.WriteUInt16(workspace.PromptTemplate, 0, (ushort)length);
#endif
    }

    private static bool AppendCommandCapture<TPlatform>(ref TPlatform platform,
        in ShellScriptStepWorkspace workspace, APTR text, uint count)
        where TPlatform : struct, IShellPlatform =>
        AppendCommandText(ref platform, in workspace, text, count, 1);

    private static bool AppendCommandText<TPlatform>(ref TPlatform platform,
        in ShellScriptStepWorkspace workspace, APTR text, uint count, uint capture)
        where TPlatform : struct, IShellPlatform
    {
        if (!CommandBufferLength(ref platform, in workspace, out var length) ||
            count >= workspace.LineCapacity - length) return false;
        for (uint i = 0; i < count; i++)
        {
            var ch = platform.ReadUInt8(text, (int)i);
            if (ch == 0) break;
            if (capture != 0 && (ch == 10 || ch == 13)) ch = (byte)' ';
            platform.WriteUInt8(workspace.Line, (int)length++, ch);
        }
        FinishCommandText(ref platform, in workspace, length);
        return true;
    }

    private static unsafe bool TrimCommandCapture<TPlatform>(ref TPlatform platform,
        in ShellScriptStepWorkspace workspace)
        where TPlatform : struct, IShellPlatform
    {
        if (!CommandBufferLength(ref platform, in workspace, out var length)) return false;
#if COPPEROS_NATIVE_SHELL
        var start = CommandExpansionAt(workspace.PromptTemplate)->CaptureStart;
#else
        var start = workspace.LineCapacity > (uint)ushort.MaxValue + 1
            ? platform.ReadUInt32(workspace.PromptTemplate, 0)
            : platform.ReadUInt16(workspace.PromptTemplate, 2);
#endif
        if (start > length) return false;
        while (length > start)
        {
            var ch = platform.ReadUInt8(workspace.Line, (int)(length - 1));
            if (ch != (byte)' ' && ch != (byte)'\t') break;
            length--;
        }
        FinishCommandText(ref platform, in workspace, length);
        return true;
    }
}

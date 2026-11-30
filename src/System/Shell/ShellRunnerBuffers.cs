using Amiga;

namespace CopperOS.Shell;

/// <summary>Exec-style memory operations used by a Shell-owned runner.</summary>
public interface IShellRunnerMemory : IAmigaGuestMemory
{
    APTR AllocateRunnerMemory(uint size);
    void FreeRunnerMemory(APTR address, uint size);
}

/// <summary>Owns the optional buffers retained across script steps.</summary>
public static class ShellRunnerBuffers
{
    public const uint RecordSize = ShellScriptRunnerCodec.Size;
    public const uint PromptBytes = ShellScriptRunnerCodec.PromptTemplateBytes;
    public const uint KeyBytes = ShellScriptRunnerCodec.KeyTemplateBytes;
    public const uint KeyResultsBytes = ShellScriptRunnerCodec.KeyResultBytes;
#if !COPPEROS_NATIVE_SHELL
    private const int ErrorCodesOffset = 48;
    private const int KeyOffset = 100;
    private const int PromptOffset = 124;
    private const int CapturePathLengthOffset = 132;
    private const int ErrorCodeBytesOffset = 136;
#endif

    public static unsafe bool EnsurePrompt<TMemory>(ref TMemory memory, APTR runner,
        ref APTR buffer) where TMemory : struct, IShellRunnerMemory
    {
#if COPPEROS_NATIVE_SHELL
        var record = ShellScriptRunnerCodec.GetMappedStorage(ref memory, runner);
        if (record == null || !EnsureBuffer(ref memory, record->PromptTemplate, PromptBytes, ref buffer))
            return false;
        record->PromptTemplate = buffer;
        return true;
#else
        return Ensure(ref memory, runner, PromptOffset, PromptBytes, ref buffer);
#endif
    }

    public static unsafe bool EnsureKeyResults<TMemory>(ref TMemory memory, APTR runner,
        ref APTR buffer, ref uint byteCount) where TMemory : struct, IShellRunnerMemory
    {
#if COPPEROS_NATIVE_SHELL
        var record = ShellScriptRunnerCodec.GetMappedStorage(ref memory, runner);
        if (record == null || buffer.IsNull != (byteCount == 0) || record->ErrorCodeBytes != byteCount ||
            !EnsureBuffer(ref memory, record->ErrorCodes, KeyResultsBytes, ref buffer)) return false;
        record->ErrorCodes = buffer;
#else
        if (!Mapped(ref memory, runner, RecordSize) ||
            buffer.IsNull != (byteCount == 0) ||
            memory.ReadUInt32(runner, ErrorCodeBytesOffset) != byteCount) return false;
        if (!Ensure(ref memory, runner, ErrorCodesOffset, KeyResultsBytes, ref buffer)) return false;
#endif
        if (byteCount == 0)
        {
            byteCount = KeyResultsBytes;
#if COPPEROS_NATIVE_SHELL
            record->ErrorCodeBytes = byteCount;
#else
            memory.WriteUInt32(runner, ErrorCodeBytesOffset, byteCount);
#endif
        }
        return true;
    }

    public static unsafe bool EnsureKey<TMemory>(ref TMemory memory, APTR runner,
        APTR frame, ref APTR buffer) where TMemory : struct, IShellRunnerMemory
    {
        if (!Mapped(ref memory, frame, ShellScriptFrameCodec.Size) ||
            ShellScriptFrameCodec.ReadMappedKeyBuffer(ref memory, frame) != buffer) return false;
#if COPPEROS_NATIVE_SHELL
        var record = ShellScriptRunnerCodec.GetMappedStorage(ref memory, runner);
        if (record == null || !EnsureBuffer(ref memory, record->ScriptKeyTemplate, KeyBytes, ref buffer)) return false;
        record->ScriptKeyTemplate = buffer;
#else
        if (!Ensure(ref memory, runner, KeyOffset, KeyBytes, ref buffer)) return false;
#endif
        ShellScriptFrameCodec.WriteMappedKeyBuffer(ref memory, frame, buffer);
        return true;
    }

    public static unsafe bool ReleaseInactivePrompt<TMemory>(ref TMemory memory, APTR runner,
        ref APTR buffer, ref uint capturePathLength, BPTR captureInput,
        ShellScriptFrameFlags flags, ShellScriptPromptExpansionPhase phase,
        ShellScriptDeferredCommandKind deferred) where TMemory : struct, IShellRunnerMemory
    {
        if (buffer.IsNull || (flags & ShellScriptFrameFlags.Interactive) != 0 ||
            phase != ShellScriptPromptExpansionPhase.None ||
            deferred != ShellScriptDeferredCommandKind.None || captureInput.IsNotNull)
            return true;
        var released = buffer;
#if COPPEROS_NATIVE_SHELL
        var record = ShellScriptRunnerCodec.GetMappedStorage(ref memory, runner);
        if (record == null || record->PromptTemplate != released) return false;
        record->PromptTemplate = APTR.Null;
        record->PromptCapturePathLength = 0;
#else
        if (!Mapped(ref memory, runner, RecordSize) ||
            memory.ReadUInt32(runner, PromptOffset) != released.Raw) return false;
        memory.WriteUInt32(runner, PromptOffset, 0);
        memory.WriteUInt32(runner, CapturePathLengthOffset, 0);
#endif
        buffer = APTR.Null;
        capturePathLength = 0;
        memory.FreeRunnerMemory(released, PromptBytes);
        return true;
    }

    public static unsafe bool ReleaseInactiveKey<TMemory>(ref TMemory memory, APTR runner,
        APTR frame, ref APTR buffer, uint storedLength, uint currentLine,
        APTR frameBuffer, uint frameLength) where TMemory : struct, IShellRunnerMemory
    {
        if (buffer.IsNull || storedLength != 0 || currentLine <= 1 ||
            frameLength != 0 || frameBuffer != buffer) return true;
        var released = buffer;
#if COPPEROS_NATIVE_SHELL
        var record = ShellScriptRunnerCodec.GetMappedStorage(ref memory, runner);
        if (record == null || record->ScriptKeyTemplate != released) return false;
#else
        if (!Mapped(ref memory, runner, RecordSize) ||
            memory.ReadUInt32(runner, KeyOffset) != released.Raw) return false;
#endif
        if (!Mapped(ref memory, frame, ShellScriptFrameCodec.Size) ||
            ShellScriptFrameCodec.ReadMappedKeyBuffer(ref memory, frame) != released) return false;
        ShellScriptFrameCodec.WriteMappedKeyBuffer(ref memory, frame, APTR.Null);
#if COPPEROS_NATIVE_SHELL
        record->ScriptKeyTemplate = APTR.Null;
#else
        memory.WriteUInt32(runner, KeyOffset, 0);
#endif
        buffer = APTR.Null;
        memory.FreeRunnerMemory(released, KeyBytes);
        return true;
    }

#if !COPPEROS_NATIVE_SHELL
    private static bool Ensure<TMemory>(ref TMemory memory, APTR runner, int offset,
        uint size, ref APTR buffer) where TMemory : struct, IShellRunnerMemory
    {
        if (!Mapped(ref memory, runner, RecordSize)) return false;
        var stored = APTR.FromPointer(memory.ReadUInt32(runner, offset));
        if (!EnsureBuffer(ref memory, stored, size, ref buffer)) return false;
        if (stored.IsNull) memory.WriteUInt32(runner, offset, buffer.Raw);
        return true;
    }
#endif

    private static bool EnsureBuffer<TMemory>(ref TMemory memory, APTR stored,
        uint size, ref APTR buffer) where TMemory : struct, IShellRunnerMemory
    {
        if (stored != buffer) return false;
        if (buffer.IsNotNull) return Mapped(ref memory, buffer, size);
        var allocated = memory.AllocateRunnerMemory(size);
        if (!Mapped(ref memory, allocated, size))
        {
            if (allocated.IsNotNull) memory.FreeRunnerMemory(allocated, size);
            return false;
        }
        buffer = allocated;
        return true;
    }

    private static bool Mapped<TMemory>(ref TMemory memory, APTR address, uint size)
        where TMemory : struct, IAmigaGuestMemory =>
        address.IsNotNull && address.Raw <= uint.MaxValue - size && memory.IsMapped(address, size);
}

using Amiga;
#if COPPEROS_NATIVE_SHELL
using CopperSharp.Sdk.Amiga;
#endif

namespace CopperOS.Shell;

/// <summary>Public process, memory and output operations for local-variable listings.</summary>
public interface IShellLocalVariableListPlatform : IShellRunnerMemory
{
    APTR CurrentVariableProcess();
    int Write(BPTR handle, APTR source, uint length);
    void SetVariableListError(DOS.Error error);
}

/// <summary>Lists the current Process's public pr_LocalVars list.</summary>
public static class ShellLocalVariableList
{
    private const uint MaximumEntries = 4096;
    private const uint NameScanBytes = 256;
    private const uint ValueColumn = 18;
#if COPPEROS_NATIVE_SHELL
    // Keep ValueColumn spaces followed by one newline for DOS Write.
    private static CString RowPadding => "                  \n";
#else
    private const uint ScratchSize = ValueColumn + 1;
#endif

    public static unsafe bool Write<TPlatform>(ref TPlatform platform, APTR cli, BPTR output, bool aliases)
        where TPlatform : struct, IShellLocalVariableListPlatform
    {
        var process = platform.CurrentVariableProcess();
        if (output.IsNull) return Fail(ref platform, DOS.Error.InvalidLock);
        if (process.IsNull || cli.IsNull || !DosProcessCodec.IsMapped(ref platform, process) ||
            !DosCommandLineInterfaceCodec.IsMapped(ref platform, cli))
            return Fail(ref platform, DOS.Error.ObjectWrongType);
#if COPPEROS_NATIVE_SHELL
        var owner = (Process*)process.Raw;
        if (owner->CommandLineInterface.Address != cli) return Fail(ref platform, DOS.Error.ObjectWrongType);
        var variables = &owner->LocalVariables;
        var list = APTR.FromPointer((uint)variables);
        var sentinel = APTR.FromPointer((uint)&variables->Tail);
        var current = variables->Head;
        var tail = variables->Tail;
        var tailPrevious = variables->TailPred;
#else
        if (DosProcessCodec.ReadCommandLineInterface(ref platform, process).Address != cli)
            return Fail(ref platform, DOS.Error.ObjectWrongType);
        var list = DosProcessCodec.LocalVariablesAddress(process);
        if (list.Raw > uint.MaxValue - MinList.Size || !platform.IsMapped(list, MinList.Size))
            return Fail(ref platform, DOS.Error.ObjectWrongType);
        var sentinel = LayersMinListCodec.TailAddress(list);
        var current = LayersMinListCodec.ReadHead(ref platform, list);
        var tail = LayersMinListCodec.ReadTail(ref platform, list);
        var tailPrevious = LayersMinListCodec.ReadTailPred(ref platform, list);
#endif
        if (current.IsNull && tail.IsNull && tailPrevious.IsNull)
        { platform.SetVariableListError(DOS.Error.None); return true; }
        if (current.IsNull || tail.IsNotNull || tailPrevious.IsNull)
            return Fail(ref platform, DOS.Error.ObjectWrongType);
#if COPPEROS_NATIVE_SHELL
        var scratch = APTR.FromPointer(CString.ToUInt32(RowPadding));
#else
        var scratch = platform.AllocateRunnerMemory(ScratchSize);
        if (scratch.IsNull || scratch.Raw > uint.MaxValue - ScratchSize || !platform.IsMapped(scratch, ScratchSize))
        {
            if (scratch.IsNotNull) platform.FreeRunnerMemory(scratch, ScratchSize);
            return Fail(ref platform, DOS.Error.NoFreeStore);
        }
        for (var i = 0; i < ValueColumn; i++) platform.WriteUInt8(scratch, i, (byte)' ');
        platform.WriteUInt8(scratch, (int)ValueColumn, (byte)'\n');
#endif
        var newline = APTR.FromPointer(scratch.Raw + ValueColumn);
        var previous = list;
        var entryType = aliases ? LocalVariableType.Alias : LocalVariableType.Variable;
        var ioFailed = false;
        var count = 0u;
        while (current != sentinel && count++ < MaximumEntries)
        {
            if (!DosLocalVarCodec.IsMapped(ref platform, current)) break;
#if COPPEROS_NATIVE_SHELL
            var variable = (LocalVar*)current.Raw;
            if (variable->Node.Predecessor != previous) break;
            var next = variable->Node.Successor;
            var type = variable->Node.Type;
#else
            if (ExecNodeCodec.ReadPredecessor(ref platform, current) != previous) break;
            var next = ExecNodeCodec.ReadSuccessor(ref platform, current);
            var type = (byte)ExecNodeCodec.ReadType(ref platform, current);
#endif
            if (next.IsNull) break;
            if (type == (byte)entryType)
            {
#if COPPEROS_NATIVE_SHELL
                var name = variable->Node.Name.Address;
#else
                var name = ExecNodeCodec.ReadName(ref platform, current).Address;
#endif
                if (!CStringCodec.TryReadLength(ref platform, name, NameScanBytes, out var nameLength) ||
                    nameLength == 0) break;
#if COPPEROS_NATIVE_SHELL
                var value = variable->Value;
                var length = variable->Length;
#elif COPPEROS_PACKAGED_SDK
                var variable = DosLocalVarCodec.Read(ref platform, current);
                var value = variable.Value;
                var length = variable.Length;
#else
                var value = DosLocalVarCodec.ReadValue(ref platform, current);
                var length = DosLocalVarCodec.ReadLength(ref platform, current);
#endif
                if (length > int.MaxValue || (length != 0 &&
                    (value.IsNull || value.Raw > uint.MaxValue - length || !platform.IsMapped(value, length)))) break;
                var padding = nameLength < ValueColumn ? ValueColumn - nameLength : 1;
                if (platform.Write(output, name, nameLength) != (int)nameLength ||
                    platform.Write(output, scratch, padding) != (int)padding ||
                    (length != 0 && platform.Write(output, value, length) != (int)length) ||
                    platform.Write(output, newline, 1) != 1)
                { ioFailed = true; break; }
            }
            previous = current;
            current = next;
        }
#if !COPPEROS_NATIVE_SHELL
        platform.FreeRunnerMemory(scratch, ScratchSize);
#endif
        if (ioFailed) return false;
        if (current != sentinel || tailPrevious != previous) return Fail(ref platform, DOS.Error.ObjectWrongType);
        platform.SetVariableListError(DOS.Error.None);
        return true;
    }

    private static bool Fail<TPlatform>(ref TPlatform platform, DOS.Error error)
        where TPlatform : struct, IShellLocalVariableListPlatform
    { platform.SetVariableListError(error); return false; }
}

using Amiga;

namespace CopperOS.Shell;

/// <summary>
/// Shell-owned MorphOS <c>Resident</c> command.
///
/// This wrapper owns only ReadArgs result ownership and bounded copies. The
/// resident list, HUNK loading, purity qualification, and mutation policy
/// remain in the DOS/Shell platform owner.
/// </summary>
public static class ResidentCommand
{
    public static unsafe int Execute<TPlatform>(
        ref TPlatform platform,
        in CommandInvocation invocation,
        APTR tokenBuffer,
        uint tokenCapacity,
        APTR nameBuffer,
        uint nameCapacity,
        APTR fileBuffer,
        uint fileCapacity,
        APTR aliasBuffer,
        uint aliasCapacity)
        where TPlatform : struct, IShellPlatform
    {
        if (invocation.Cli.IsNull || invocation.Output.IsNull ||
            tokenBuffer.IsNull || nameBuffer.IsNull || fileBuffer.IsNull ||
            aliasBuffer.IsNull || tokenCapacity == 0 || nameCapacity == 0 ||
            fileCapacity == 0 || aliasCapacity == 0 ||
            RangesOverlap(tokenBuffer, tokenCapacity, nameBuffer, nameCapacity) ||
            RangesOverlap(tokenBuffer, tokenCapacity, fileBuffer, fileCapacity) ||
            RangesOverlap(tokenBuffer, tokenCapacity, aliasBuffer, aliasCapacity) ||
            RangesOverlap(nameBuffer, nameCapacity, fileBuffer, fileCapacity) ||
            RangesOverlap(nameBuffer, nameCapacity, aliasBuffer, aliasCapacity) ||
            RangesOverlap(fileBuffer, fileCapacity, aliasBuffer, aliasCapacity))
            return (int)ShellCommandResult.Fail;

        if (!ReadArgsCommandSupport.TryRead(ref platform, in invocation,
                tokenBuffer, tokenCapacity, ReadArgsCommandTemplate.Resident,
                ResidentReadArgsResultRecord.Size, out var resultArray, out var rdArgs))
            return (int)ShellCommandResult.Error;

#if COPPEROS_NATIVE_SHELL
        var read = ShellReadArgsResultCursorCodec.IsMappedRecord(ref platform,
            resultArray, ResidentReadArgsResultRecord.Size);
        var parsed = (ResidentReadArgsResultRecord*)resultArray.Raw;
#else
        var read = ResidentReadArgsResultRecordCodec.TryRead(ref platform, resultArray, out var decoded);
        var parsed = &decoded;
#endif
        var request = default(ShellResidentManagementRequest);
        var prepared = false;
        if (read)
        {
            request.Name = parsed->Name;
            request.File = parsed->File;
            request.Alias = parsed->Alias;
            prepared = CopyOptional(ref platform, ref request.Name, nameBuffer, nameCapacity,
                    out request.NameLength) &&
                CopyOptional(ref platform, ref request.File, fileBuffer, fileCapacity,
                    out request.FileLength) &&
                CopyOptional(ref platform, ref request.Alias, aliasBuffer, aliasCapacity,
                    out request.AliasLength) &&
                ValidSwitchResult(parsed->Remove) && ValidSwitchResult(parsed->Add) &&
                ValidSwitchResult(parsed->Replace) && ValidSwitchResult(parsed->Force) &&
                ValidSwitchResult(parsed->System) && ValidSwitchResult(parsed->Defer);
            if (prepared)
            {
                // Both accepted true results have the low bit set.
                request.Remove = parsed->Remove & 1u;
                request.Add = parsed->Add & 1u;
                request.Replace = parsed->Replace & 1u;
                request.RequireExisting = request.Replace;
                request.Force = parsed->Force & 1u;
                request.System = parsed->System & 1u;
                request.Defer = parsed->Defer & 1u;
            }
        }
        platform.FreeArgs(rdArgs);
        if (!prepared) return (int)ShellCommandResult.Error;

        var operationCount = request.Remove + request.Add + request.Replace;
        var aliasOperation = request.Alias.IsNotNull;
        if (!aliasOperation && request.File.IsNull && request.NameLength != 0 &&
            operationCount == 1 && (request.Remove != 0 || request.Replace != 0))
        {
            var internalCommand = ShellInternalCommandResolver.Resolve(ref platform,
                request.Name, request.NameLength);
            if (internalCommand != ShellInternalCommand.Unknown)
            {
                if (!platform.TryGetInternalCommandEnabled(invocation.Cli,
                        (uint)internalCommand, out var enabled))
                    return (int)ShellCommandResult.Fail;
                if (request.Remove != 0 || enabled == 0)
                    return platform.TrySetInternalCommandEnabled(invocation.Cli,
                            (uint)internalCommand, request.Remove != 0 ? 0u : 1u)
                        ? (int)ShellCommandResult.Ok
                        : (int)ShellCommandResult.Fail;
            }
        }
        // A lone NAME is a filename, even without a directory component.
        // Remove instead identifies an existing resident entry by name.
        if (!aliasOperation && request.Remove == 0 && request.File.IsNull &&
            request.Name.IsNotNull)
        {
            if (!ReadArgsCommandSupport.CopyCString(ref platform, nameBuffer,
                    fileBuffer, fileCapacity, out request.FileLength))
                return (int)ShellCommandResult.Error;
            request.File = fileBuffer;
            request.Name = APTR.Null;
        }
        if (!aliasOperation && request.Name.IsNull && request.File.IsNotNull)
        {
            var part = FilePartOffset(ref platform, fileBuffer, request.FileLength);
            if (!ReadArgsCommandSupport.CopyCString(ref platform,
                    APTR.FromPointer(fileBuffer.Raw + part), nameBuffer,
                    nameCapacity, out request.NameLength))
                return (int)ShellCommandResult.Error;
            request.Name = nameBuffer;
        }
        if (operationCount > 1 ||
            (aliasOperation && (request.File.IsNotNull || request.Remove != 0 ||
                request.Force != 0 || request.Defer != 0)) ||
            (!aliasOperation && request.File.IsNull &&
                (request.Add != 0 || request.Force != 0 || request.Defer != 0)))
            return (int)ShellCommandResult.Error;

        if (request.Name.IsNull && request.File.IsNull && !aliasOperation && request.Remove == 0)
            return platform.TryListResidents(invocation.Cli, invocation.Output, request.System)
                ? (int)ShellCommandResult.Ok : (int)ShellCommandResult.Warn;
        if (operationCount == 0)
        {
            if (aliasOperation) request.Add = 1;
            else request.Replace = 1;
        }
        request.Output = invocation.DiagnosticOutput;
        var success = platform.TryManageResident(invocation.Cli,
            in request);
        // V40 reports DOS resident-list failures as WARN and keeps IoErr as
        // the CLI secondary result; parser failures have their own result.
        if (!success) return (int)ShellCommandResult.Warn;
        return (int)ShellCommandResult.Ok;
    }

    // Shift the accepted DOS switch values (-1, 0 and 1) to an unsigned range.
    private static bool ValidSwitchResult(uint value) =>
        unchecked(value + 1u) <= 2u;

    private static uint FilePartOffset<TPlatform>(ref TPlatform platform,
        APTR text, uint length) where TPlatform : struct, IShellPlatform
    {
        var part = 0u;
        for (var i = 0u; i < length; i++)
        {
            var value = platform.ReadUInt8(text, (int)i);
            if (value == (byte)':' || value == (byte)'/') part = i + 1;
        }
        return part;
    }

    private static bool CopyOptional<TPlatform>(
        ref TPlatform platform,
        ref APTR argument,
        APTR destination,
        uint capacity,
        out uint length)
        where TPlatform : struct, IShellPlatform
    {
        length = 0;
        if (argument.IsNull)
            return true;
        if (!ReadArgsCommandSupport.CopyCString(
                ref platform, argument, destination, capacity, out length))
            return false;
        argument = destination;
        return true;
    }

    private static bool RangesOverlap(
        APTR first,
        uint firstLength,
        APTR second,
        uint secondLength)
    {
        if (first.Raw > uint.MaxValue - firstLength ||
            second.Raw > uint.MaxValue - secondLength)
            return true;
        var firstEnd = first.Raw + firstLength;
        var secondEnd = second.Raw + secondLength;
        return first.Raw < secondEnd && second.Raw < firstEnd;
    }
}

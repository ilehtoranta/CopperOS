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
    public static int Execute<TPlatform>(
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

        if (!ReadArgsCommandSupport.Prepare(ref platform, tokenBuffer,
                tokenCapacity, ReadArgsCommandTemplate.Resident,
                ResidentReadArgsResultRecord.Size,
                out var resultArray, out var templateLength))
            return (int)ShellCommandResult.Error;
        if (!platform.TryReadArgs(invocation.ArgumentText,
                invocation.ArgumentLength, tokenBuffer, templateLength,
                resultArray, ResidentReadArgsResultRecord.Size,
                out var rdArgs) || rdArgs.IsNull)
            return (int)ShellCommandResult.Error;

        if (!ResidentReadArgsResultRecordCodec.TryRead(ref platform,
                resultArray, out var parsed))
        {
            platform.FreeArgs(rdArgs);
            return (int)ShellCommandResult.Error;
        }

        if (!CopyOptional(ref platform, ref parsed.Name, nameBuffer, nameCapacity,
                out var nameLength) ||
            !CopyOptional(ref platform, ref parsed.File, fileBuffer, fileCapacity,
                out var fileLength) ||
            !CopyOptional(ref platform, ref parsed.Alias, aliasBuffer, aliasCapacity,
                out var aliasLength))
        {
            platform.FreeArgs(rdArgs);
            return (int)ShellCommandResult.Error;
        }

        platform.FreeArgs(rdArgs);

        if (!ValidSwitchResult(parsed.Remove) ||
            !ValidSwitchResult(parsed.Add) ||
            !ValidSwitchResult(parsed.Replace) ||
            !ValidSwitchResult(parsed.Force) ||
            !ValidSwitchResult(parsed.System) ||
            !ValidSwitchResult(parsed.Defer))
            return (int)ShellCommandResult.Error;

        // Both accepted true results have the low bit set.
        var remove = parsed.Remove & 1u;
        var add = parsed.Add & 1u;
        var replace = parsed.Replace & 1u;
        var force = parsed.Force & 1u;
        var system = parsed.System & 1u;
        var defer = parsed.Defer & 1u;
        var operationCount = remove + add + replace;
        var aliasOperation = parsed.Alias.IsNotNull;
        var internalCommand = nameLength == 0
            ? ShellInternalCommand.Unknown
            : ShellInternalCommandResolver.Resolve(ref platform, nameBuffer,
                nameLength);
        if (!aliasOperation && parsed.File.IsNull && internalCommand !=
                ShellInternalCommand.Unknown && operationCount == 1 &&
            (remove != 0 || replace != 0))
        {
            if (!platform.TryGetInternalCommandEnabled(invocation.Cli,
                    (uint)internalCommand, out var enabled))
                return (int)ShellCommandResult.Fail;
            if (remove != 0 || (replace != 0 && enabled == 0))
                return platform.TrySetInternalCommandEnabled(invocation.Cli,
                        (uint)internalCommand, remove != 0 ? 0u : 1u)
                    ? (int)ShellCommandResult.Ok
                    : (int)ShellCommandResult.Fail;
        }
        // A lone NAME is a filename, even without a directory component.
        // Remove instead identifies an existing resident entry by name.
        if (!aliasOperation && remove == 0 && parsed.File.IsNull &&
            parsed.Name.IsNotNull)
        {
            if (!ReadArgsCommandSupport.CopyCString(ref platform, nameBuffer,
                    fileBuffer, fileCapacity, out fileLength))
                return (int)ShellCommandResult.Error;
            parsed.File = fileBuffer;
            parsed.Name = APTR.Null;
        }
        if (!aliasOperation && parsed.Name.IsNull && parsed.File.IsNotNull)
        {
            var part = FilePartOffset(ref platform, fileBuffer, fileLength);
            if (!ReadArgsCommandSupport.CopyCString(ref platform,
                    APTR.FromPointer(fileBuffer.Raw + part), nameBuffer,
                    nameCapacity, out nameLength))
                return (int)ShellCommandResult.Error;
            parsed.Name = nameBuffer;
        }
        if (operationCount > 1 ||
            (aliasOperation && (parsed.File.IsNotNull || remove != 0 ||
                force != 0 || defer != 0)) ||
            (!aliasOperation && parsed.File.IsNull &&
                (add != 0 || force != 0 || defer != 0)))
            return (int)ShellCommandResult.Error;

        if (parsed.Name.IsNull && parsed.File.IsNull && !aliasOperation && remove == 0)
            return platform.TryListResidents(invocation.Cli, invocation.Output, system)
                ? (int)ShellCommandResult.Ok : (int)ShellCommandResult.Warn;
        if (operationCount == 0)
        {
            if (aliasOperation) add = 1;
            else replace = 1;
        }
        var request = new ShellResidentManagementRequest
        {
            Output = invocation.DiagnosticOutput,
            Name = parsed.Name,
            NameLength = nameLength,
            File = parsed.File,
            FileLength = fileLength,
            Alias = parsed.Alias,
            AliasLength = aliasLength,
            Remove = remove,
            Add = add,
            Replace = replace,
            Force = force,
            System = system,
            Defer = defer,
            RequireExisting = parsed.Replace & 1u,
        };
        var success = platform.TryManageResident(invocation.Cli,
            in request);
        // V40 reports DOS resident-list failures as WARN and keeps IoErr as
        // the CLI secondary result; parser failures have their own result.
        if (!success) return (int)ShellCommandResult.Warn;
        return (int)ShellCommandResult.Ok;
    }

    private static bool ValidSwitchResult(uint value) =>
        value == 0 || value == 1 || value == uint.MaxValue;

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

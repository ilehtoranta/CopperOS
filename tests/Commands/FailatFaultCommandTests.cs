using Amiga;
using CopperOS.Shell;

namespace CopperOS.Commands.Tests;

public sealed class FailatFaultCommandTests
{
    private static ShellCommandWorkspace FaultReadArgsWorkspace() => new()
    { Token = new APTR(80), TokenCapacity = 32, ErrorCodes = APTR.Null, ErrorCodeCapacity = FaultCommand.MaximumErrorCodes * 4 };

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(20)] [InlineData(256)]
    public void Fault_can_use_ReadArgs_storage_at_full_capacity(int count)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.ClobberFaultReadArgs = true; platform.Store.FaultText = "translated\n";
        var text = string.Join(" ", Enumerable.Repeat("205", count));
        var source = platform.Store.PutAt(2048, text); var invocation = CreateInvocation(source, text.Length);
        var workspace = FaultReadArgsWorkspace();
        Assert.Equal((int)ShellCommandResult.Ok, ShellCommandDispatcher.Dispatch(ref platform, in invocation, ShellInternalCommand.Fault, in workspace));
        Assert.Equal((uint)count, platform.Store.FaultCount); Assert.Equal(count, platform.Store.FaultCodes.Count);
        Assert.All(platform.Store.FaultCodes, value => Assert.Equal(205u, value));
        Assert.Equal(1, platform.Store.FreeArgsCount); Assert.Equal(0u, platform.ReadUInt32(new APTR(4200), 0));
        Assert.Equal("translated\n", platform.Store.OutputText);
    }

    [Fact]
    public void Fault_flat_storage_retains_numeric_zero_inside_the_list()
    {
        EchoCommandTests.TestShellPlatform platform = new(); platform.Store.ClobberFaultReadArgs = true;
        var source = platform.Store.PutAt(2048, "205 0 103"); var invocation = CreateInvocation(source, 9);
        var workspace = FaultReadArgsWorkspace();
        Assert.Equal(0, ShellCommandDispatcher.Dispatch(ref platform, in invocation, ShellInternalCommand.Fault, in workspace));
        Assert.Equal(new uint[] { 205, 0, 103 }, platform.Store.FaultCodes); Assert.Equal(1, platform.Store.FreeArgsCount);
    }

    [Theory]
    [InlineData("")] [InlineData("205 bad")]
    public void Fault_flat_storage_rejects_bad_input_without_output(string text)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        var source = platform.Store.PutAt(2048, text); var invocation = CreateInvocation(source, text.Length);
        var workspace = FaultReadArgsWorkspace();
        Assert.Equal((int)ShellCommandResult.Error, ShellCommandDispatcher.Dispatch(ref platform, in invocation, ShellInternalCommand.Fault, in workspace));
        Assert.Equal(0u, platform.Store.FaultCount); Assert.Empty(platform.Store.OutputText);
    }

    [Fact]
    public void Fault_flat_storage_rejects_257_codes_before_printing()
    {
        EchoCommandTests.TestShellPlatform platform = new(); platform.Store.ClobberFaultReadArgs = true;
        var text = string.Join(" ", Enumerable.Repeat("205", 257));
        var source = platform.Store.PutAt(2048, text); var invocation = CreateInvocation(source, text.Length);
        var workspace = FaultReadArgsWorkspace();
        Assert.Equal((int)ShellCommandResult.Error, ShellCommandDispatcher.Dispatch(ref platform, in invocation, ShellInternalCommand.Fault, in workspace));
        Assert.Empty(platform.Store.OutputText); Assert.Equal(1, platform.Store.FreeArgsCount);
    }

    [Fact]
    public void Fault_flat_storage_frees_ReadArgs_after_output_failure()
    {
        EchoCommandTests.TestShellPlatform platform = new(); platform.Store.ClobberFaultReadArgs = true; platform.Store.FaultFailure = true;
        var source = platform.Store.PutAt(2048, "205"); var invocation = CreateInvocation(source, 3);
        var workspace = FaultReadArgsWorkspace();
        Assert.Equal((int)ShellCommandResult.Fail, ShellCommandDispatcher.Dispatch(ref platform, in invocation, ShellInternalCommand.Fault, in workspace));
        Assert.Equal(1, platform.Store.FreeArgsCount); Assert.Equal(0u, platform.ReadUInt32(new APTR(4200), 0));
    }

    [Fact]
    public void Explicit_Fault_buffer_API_still_requires_its_buffer()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        var source = platform.Store.PutAt(2048, "205"); var invocation = CreateInvocation(source, 3);
        Assert.Equal((int)ShellCommandResult.Fail, FaultCommand.Execute(ref platform, in invocation, new APTR(80), 32, APTR.Null, 1024));
        Assert.Equal(0, platform.Store.ReadArgsCount);
    }

    [Fact]
    public void Failat_updates_the_cli_failure_limit()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        string commandLine = "5";
        APTR source = platform.Store.PutAt(16, commandLine);
        CommandInvocation invocation = CreateInvocation(source, commandLine.Length);

        int result = FailatCommand.Execute(
            ref platform,
            in invocation,
            new APTR(80),
            32);

        Assert.Equal((int)ShellCommandResult.Ok, result);
        Assert.Equal((uint)5, platform.Store.FailureLimit);
        Assert.Equal(1, platform.Store.WriteFailureLimitCount);
        Assert.Equal(1, platform.Store.ReadArgsCount);
        Assert.Equal(1, platform.Store.FreeArgsCount);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("bad")]
    [InlineData("5 extra")]
    public void Failat_rejects_nonpositive_invalid_or_extra_arguments(string commandLine)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR source = commandLine.Length == 0
            ? APTR.Null
            : platform.Store.PutAt(16, commandLine);
        CommandInvocation invocation = CreateInvocation(source, commandLine.Length);

        int result = FailatCommand.Execute(
            ref platform,
            in invocation,
            new APTR(80),
            32);

        Assert.Equal((int)ShellCommandResult.Error, result);
        Assert.Equal((uint)10, platform.Store.FailureLimit);
        Assert.Equal(0, platform.Store.WriteFailureLimitCount);
    }

    [Theory]
    [InlineData(5u, "5")]
    [InlineData(uint.MaxValue, "4294967295")]
    public void Failat_without_an_argument_displays_the_current_cli_limit(uint limit, string text)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.FailureLimit = limit;
        CommandInvocation invocation = CreateInvocation(APTR.Null, 0);

        int result = FailatCommand.Execute(
            ref platform,
            in invocation,
            new APTR(80),
            32);

        Assert.Equal((int)ShellCommandResult.Ok, result);
        Assert.Equal("Fail limit: " + text + "\n", platform.Store.OutputText);
        Assert.Equal(0, platform.Store.WriteFailureLimitCount);
        Assert.Equal(1, platform.Store.ReadArgsCount);
        Assert.Equal(1, platform.Store.FreeArgsCount);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(13)]
    [InlineData(14)]
    public void Failat_stops_at_the_first_output_error(int failedByte)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.FailureLimit = 21;
        platform.Store.FailByteWriteAt = failedByte;
        var invocation = CreateInvocation(APTR.Null, 0);

        var result = FailatCommand.Execute(ref platform, in invocation, new APTR(80), 32);

        Assert.Equal((int)ShellCommandResult.Error, result);
        Assert.Equal("Fail limit: 21\n"[..failedByte], platform.Store.OutputText);
        Assert.Equal(failedByte + 1, platform.Store.ByteWriteAttempts);
    }

    [Fact]
    public void Failat_maps_a_dos_failure_without_mutating_the_limit()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.WriteFailureLimitFailure = true;
        string commandLine = "20";
        APTR source = platform.Store.PutAt(16, commandLine);
        CommandInvocation invocation = CreateInvocation(source, commandLine.Length);

        int result = FailatCommand.Execute(
            ref platform,
            in invocation,
            new APTR(80),
            32);

        Assert.Equal((int)ShellCommandResult.Fail, result);
        Assert.Equal((uint)10, platform.Store.FailureLimit);
        Assert.Equal(0, platform.Store.WriteFailureLimitCount);
    }

    [Fact]
    public void Fault_passes_multiple_numeric_codes_to_the_dos_owner()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        platform.Store.FaultText = "Fault 204: directory not found\n" +
            "Fault 205: object not found\n";
        string commandLine = "204 205";
        APTR source = platform.Store.PutAt(16, commandLine);
        CommandInvocation invocation = CreateInvocation(source, commandLine.Length);

        int result = FaultCommand.Execute(
            ref platform,
            in invocation,
            new APTR(80),
            32,
            new APTR(160),
            64);

        Assert.Equal((int)ShellCommandResult.Ok, result);
        Assert.Equal((uint)2, platform.Store.FaultCount);
        Assert.Equal((uint)204, platform.Store.FaultCodes[0]);
        Assert.Equal((uint)205, platform.Store.FaultCodes[1]);
        Assert.Equal(platform.Store.FaultText, platform.Store.OutputText);
        Assert.Equal(1, platform.Store.ReadArgsCount);
        Assert.Equal(1, platform.Store.FreeArgsCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("204 bad")]
    public void Fault_rejects_missing_or_malformed_codes_without_output(string commandLine)
    {
        EchoCommandTests.TestShellPlatform platform = new();
        APTR source = commandLine.Length == 0
            ? APTR.Null
            : platform.Store.PutAt(16, commandLine);
        CommandInvocation invocation = CreateInvocation(source, commandLine.Length);

        int result = FaultCommand.Execute(
            ref platform,
            in invocation,
            new APTR(80),
            32,
            new APTR(160),
            64);

        Assert.Equal((int)ShellCommandResult.Error, result);
        Assert.Equal((uint)0, platform.Store.FaultCount);
        Assert.Equal(string.Empty, platform.Store.OutputText);
    }

    [Fact]
    public void Fault_rejects_more_codes_than_the_caller_buffer_can_hold()
    {
        EchoCommandTests.TestShellPlatform platform = new();
        string commandLine = "1 2";
        APTR source = platform.Store.PutAt(16, commandLine);
        CommandInvocation invocation = CreateInvocation(source, commandLine.Length);

        int result = FaultCommand.Execute(
            ref platform,
            in invocation,
            new APTR(80),
            32,
            new APTR(160),
            4);

        Assert.Equal((int)ShellCommandResult.Error, result);
        Assert.Equal((uint)0, platform.Store.FaultCount);
        Assert.Equal(string.Empty, platform.Store.OutputText);
    }

    private static CommandInvocation CreateInvocation(APTR source, int length) => new(
        source,
        (uint)length,
        APTR.Null,
        APTR.Null,
        BPTR.Null,
        new BPTR(1),
        BPTR.Null,
        BPTR.Null,
        new APTR(8),
        0,
        0);
}

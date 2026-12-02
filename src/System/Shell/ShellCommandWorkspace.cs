using System.Runtime.CompilerServices;
using Amiga;

namespace CopperOS.Shell;

/// <summary>
/// Caller-owned guest buffers shared by one Shell command dispatch.
///
/// The workspace is a value type so a native Shell frame can keep all
/// temporary storage explicit. Commands never retain these pointers after
/// their entry returns.
/// </summary>
public struct ShellCommandWorkspace
{
    internal APTR _token;
    internal uint _tokenCapacity;
    internal APTR _first;
    internal uint _firstCapacity;
    internal APTR _second;
    internal uint _secondCapacity;
    internal APTR _third;
    internal uint _thirdCapacity;
    internal APTR _fourth;
    internal uint _fourthCapacity;
    internal APTR _errorCodes;
    internal uint _errorCodeCapacity;

    public ShellCommandWorkspace(
        APTR token,
        uint tokenCapacity,
        APTR first,
        uint firstCapacity,
        APTR second,
        uint secondCapacity,
        APTR third,
        uint thirdCapacity,
        APTR fourth,
        uint fourthCapacity,
        APTR errorCodes,
        uint errorCodeCapacity)
    {
        Token = token;
        TokenCapacity = tokenCapacity;
        First = first;
        FirstCapacity = firstCapacity;
        Second = second;
        SecondCapacity = secondCapacity;
        Third = third;
        ThirdCapacity = thirdCapacity;
        Fourth = fourth;
        FourthCapacity = fourthCapacity;
        ErrorCodes = errorCodes;
        ErrorCodeCapacity = errorCodeCapacity;
    }

    // Native dispatch loads only the workspace fields used by its command.
    public APTR Token
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _token;
        set => _token = value;
    }
    public uint TokenCapacity
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _tokenCapacity;
        set => _tokenCapacity = value;
    }
    public APTR First
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _first;
        set => _first = value;
    }
    public uint FirstCapacity
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _firstCapacity;
        set => _firstCapacity = value;
    }
    public APTR Second
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _second;
        set => _second = value;
    }
    public uint SecondCapacity
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _secondCapacity;
        set => _secondCapacity = value;
    }
    public APTR Third
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _third;
        set => _third = value;
    }
    public uint ThirdCapacity
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _thirdCapacity;
        set => _thirdCapacity = value;
    }
    public APTR Fourth { readonly get => _fourth; set => _fourth = value; }
    public uint FourthCapacity { readonly get => _fourthCapacity; set => _fourthCapacity = value; }
    public APTR ErrorCodes
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _errorCodes;
        set => _errorCodes = value;
    }
    public uint ErrorCodeCapacity
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly get => _errorCodeCapacity;
        set => _errorCodeCapacity = value;
    }
}

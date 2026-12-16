using System.Buffers.Binary;
using System.Text;
using Amiga;
using CopperSharp.Compiler;
using CopperSharp.Targets.Amiga;
using CopperOS.AsyncIO;

internal static class Program
{
    // One resident hunk. The entry and every exported vector are compiled C#.
    // Append the autoinit records after the code to preserve its relocation addends.
    public static void Main(string[] args)
    {
        if (args.Length != 1) throw new ArgumentException("Expected a destination library path");
        string[] vectors = ["Open", "Close", "Expunge", "Reserved", "OpenAsync", "OpenAsyncFromFH",
            "CloseAsync", "SeekAsync", "ReadAsync", "WriteAsync", "ReadCharAsync", "WriteCharAsync",
            "ReadLineAsync", "WriteLineAsync", "FGetsAsync", "FGetsLenAsync", "PeekAsync",
            .. Enumerable.Repeat("Reserved", 15), "ReadAsyncPkt", "SeekAsync64"];
        const string prefix = "copperos.asyncio.";
        var result = AmigaM68kCompiler.Compile(new M68kCompilationRequest
        {
            AssemblyPath = typeof(AsyncLibrary).Assembly.Location,
            EntryPoint = "CopperOS.AsyncIO.AsyncLibrary::Entry",
            IncludedExportNames = vectors.Append("Init").Distinct().Select(name => prefix + name).ToArray(),
            ManagedAssemblyPaths = Directory.GetFiles(AppContext.BaseDirectory, "CopperSharp.*.dll"),
            Cpu = M68kCpuTarget.M68000, FloatingPoint = M68kFloatingPointMode.Disabled,
            ClrPolicy = M68kClrPolicy.Always, ExceptionMode = M68kExceptionMode.Yolo,
            OutputFormat = M68kOutputFormat.Hunk, RuntimeProfile = M68kRuntimeProfile.Resident,
            PeepholeOptimization = M68kPeepholeOptimizationMode.Bounded,
            MemoryManagement = M68kMemoryManagement.None,
            Hunk = new HunkOutputOptions { IncludeSymbols = false }
        });
        if (result.FrameworkAnalysis.ManagedAllocationSites.Any() || result.NativeCompatibility.FatalMachineFaultSiteCount != 0)
            throw new InvalidDataException("Unsafe native library image");
        uint Export(string name) => result.Symbols.Single(s => s.Name == prefix + name).Address;
        var relocations = result.Relocations.Select(r => r.Offset).ToList();
        var residentOffset = Align4(result.Code.Length);
        var autoInitOffset = Align4(residentOffset + (int)Resident.Size);
        var tableOffset = autoInitOffset + (int)ResidentAutoInit.Size;
        var nameOffset = tableOffset + 4*(vectors.Length+1);
        var name = Ascii("asyncio.library");
        var idOffset = nameOffset + name.Length;
        var id = Ascii(AsyncLibrary.Id);
        var code = new byte[Align4(idOffset + id.Length)];
        result.Code.CopyTo(code, 0);
        name.CopyTo(code, nameOffset); id.CopyTo(code, idOffset);
        var memory = new ImageMemory(code);
        var resident = new Resident
        {
            MatchWord = 0x4AFC, MatchTag = APTR.FromPointer((uint)residentOffset),
            EndSkip = APTR.FromPointer((uint)code.Length), Flags = ResidentFlags.AutoInit,
            Version = 51, Type = (byte)NodeType.Library, Name = STRPTR.FromPointer((uint)nameOffset),
            IdString = STRPTR.FromPointer((uint)idOffset), Init = APTR.FromPointer((uint)autoInitOffset)
        };
        var autoInit = new ResidentAutoInit
        {
            DataSize = AsyncLibrary.DataSize, FunctionTable = APTR.FromPointer((uint)tableOffset),
            StructureTable = APTR.Null, InitFunction = APTR.FromPointer(Export("Init"))
        };
        ExecResidentCodec.Write(ref memory, resident.MatchTag, resident);
        ExecResidentAutoInitCodec.Write(ref memory, resident.Init, autoInit);
        for (var index = 0; index < vectors.Length; index++)
        {
            memory.WriteUInt32(autoInit.FunctionTable, index*4, Export(vectors[index]));
            relocations.Add(tableOffset + index*4);
        }
        memory.WriteUInt32(autoInit.FunctionTable, vectors.Length*4, uint.MaxValue);
        foreach (var field in new[] { ExecLayout.Resident.MatchTag, ExecLayout.Resident.EndSkip,
            ExecLayout.Resident.Name, ExecLayout.Resident.IdString, ExecLayout.Resident.Init })
            relocations.Add(residentOffset + field);
        relocations.Add(autoInitOffset + ExecLayout.ResidentAutoInit.FunctionTable);
        relocations.Add(autoInitOffset + ExecLayout.ResidentAutoInit.InitFunction);
        relocations.Sort();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);
        File.WriteAllBytes(args[0], WriteHunk(code, relocations));
    }

    private static byte[] WriteHunk(byte[] code, IReadOnlyList<int> relocations)
    {
        // Exactly one CODE hunk. No executable startup is needed to initialize it.
        using var output = new MemoryStream();
        void Long(uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            output.Write(bytes);
        }
        Long(0x3F3); // HUNK_HEADER
        Long(0); // No resident-name string table (unrelated to Exec Resident records).
        Long(1);
        Long(0);
        Long(0);
        Long(checked((uint)code.Length / 4));
        Long(0x3E9); // HUNK_CODE
        Long(checked((uint)code.Length / 4));
        output.Write(code);
        Long(0x3EC); // HUNK_RELOC32
        Long(checked((uint)relocations.Count));
        Long(0); // All addresses are relative to this same hunk.
        foreach (var offset in relocations) Long(checked((uint)offset));
        Long(0);
        Long(0x3F2); // HUNK_END
        return output.ToArray();
    }

    private static int Align4(int value) => checked(value + 3) & ~3;
    private static byte[] Ascii(string value)
    {
        if (value.Any(character => character is '\0' or > '\x7F'))
            throw new InvalidDataException("Resident text must be non-NUL ASCII.");
        return Encoding.ASCII.GetBytes(value + '\0');
    }

    private readonly struct ImageMemory(byte[] bytes) : IAmigaGuestMemory
    {
        private Span<byte> Slice(APTR address, int offset, int count) =>
            bytes.AsSpan(checked((int)address.Raw + offset), count);
        public bool IsMapped(APTR address, uint byteSize) => byteSize != 0 &&
            (ulong)address.Raw + byteSize <= (uint)bytes.Length;
        public byte ReadUInt8(APTR address, int offset = 0) => Slice(address, offset, 1)[0];
        public ushort ReadUInt16(APTR address, int offset = 0) =>
            BinaryPrimitives.ReadUInt16BigEndian(Slice(address, offset, 2));
        public uint ReadUInt32(APTR address, int offset = 0) =>
            BinaryPrimitives.ReadUInt32BigEndian(Slice(address, offset, 4));
        public void WriteUInt8(APTR address, int offset, byte value) => Slice(address, offset, 1)[0] = value;
        public void WriteUInt16(APTR address, int offset, ushort value) =>
            BinaryPrimitives.WriteUInt16BigEndian(Slice(address, offset, 2), value);
        public void WriteUInt32(APTR address, int offset, uint value) =>
            BinaryPrimitives.WriteUInt32BigEndian(Slice(address, offset, 4), value);
        public void Clear(APTR address, uint byteCount) => Slice(address, 0, checked((int)byteCount)).Clear();
        public void Copy(APTR source, APTR destination, uint byteCount) =>
            Slice(source, 0, checked((int)byteCount)).CopyTo(Slice(destination, 0, checked((int)byteCount)));
    }
}

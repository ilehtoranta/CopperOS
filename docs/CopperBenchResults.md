# CopperBench memory audit and verification on 17 December 2026

## Configuration and build

The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator. Isolated
checkouts used CopperOS `bb07ef6f`, CopperStart `ca8548b9`,
CopperSharp68k `3e7e2649`, CopperFS `b2e92ed0` and CopperScreen
`5475f8e2`. This build includes the CopperStart changes in the archive and
updated CopperOS documentation. The two banks use the CopperBench
profile and Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `3cd21cec548ac8a5ad9bdf8de020f585bf7e4c6bf2fbecd4375b5f9facf0863c` |
| Desktop ROM | 524,288 | `a35d12bff5ab63804705d377786f5e7f9ed781d4e1fd20e98c8be1dcd28ed251` |
| CopperBench.adf | 901,120 | `40f1ac7057122f107f9820758c0dd801ce7aa7f28245ba670d67444491d1d1e4` |

The compiler maps show 513,956 bytes in the reset image and 374,334
bytes in the desktop image before linking 77,178 bytes of graphics.
Both report zero managed allocation sites. Guest Exec allocations are
measured below.

The original boot checksum passed. The filesystem verifier checked a
private copy with a normalized boot block. All four files matched their
inputs by hash. The minimal disk contains LoadWB (292 bytes), CopperInfo
(2,736 bytes), asyncio.library (6,940 bytes) and Startup-Sequence (16 bytes).
The optional command test used a separate floppy with CopperShell
(161,808 bytes) installed in L:.

## Allocation audit

The 640 × 256 PAL bitmap still has two bitplanes, 80 bytes per row and
four colours. It uses 40,960 bytes. No screen or stream buffer was reduced.

- **Boot stack.** Exec reserves an initial 4 KiB user stack inside its
  system area. After the boot block returned, DOS allocated another
  4 KiB for the same task and kept it while waiting. The CopperBench
  profile reuses the initial stack when the recorded task and stack
  bounds are consistent and the stack is below the supervisor stack.
  Otherwise it keeps the original allocation path. Exec publishes the
  actual supervisor bounds before it computes its checksum.
- **RAM Disk.** The handler processes one packet at a time and walks
  directories iteratively. Its private stack changes from 4 KiB to
  2 KiB in this profile. Application and physical disk handler stacks
  are unchanged. The RAM disk retains its 512-byte data blocks.
- **Volumes and shortcuts.** Each mounted volume used to take 280 bytes.
  A size prefix, list fields, name, colon and terminator take 22 bytes
  plus the DOS name length before alignment. Each initial volume costs
  32 bytes. A shortcut retains 152 bytes plus its path and artwork.
  The 260-byte FileInfoBlock used by Examine is released before
  allocating the shortcut, saving 128 bytes per retained shortcut.
  Temporary Disk.info and backdrop buffers use the high end of memory.
- **Drawer pages.** Changing the sort key or filter reuses the existing
  1,360-byte page. A sorted page turn copies only one 132-byte boundary
  row into the scan buffer, saving 1,224 bytes of peak allocation after
  alignment compared with a second full page. Allocation failure before
  the scan leaves the outgoing page intact. Icon page turns still hold
  the old page while retrieving incoming artwork from the cache.

## Measurements

The baseline was the clean main build from the five revisions above.
Both runs used the same desktop fixtures for the six samples. The harness read
the guest Exec free list, checked the bounds and sum against the memory
header and examined the live screen bitmap. All sizes below are bytes.
Each pair shows **previous → updated**. Outside counts free bytes outside
the largest contiguous block.

| Sampling point | Free | Largest block | Outside | Free blocks |
| --- | ---: | ---: | ---: | ---: |
| Packaged disk after EndCLI | 319,480 → 326,120 | 316,864 → 323,288 | 2,616 → 2,832 | 16 → 17 |
| Two open drawers after icon edits | 312,000 → 318,768 | 299,912 → 306,792 | 12,088 → 11,976 | 25 → 21 |
| Before queueing the two copies | 305,432 → 312,096 | 292,648 → 299,400 | 12,784 → 12,696 | 29 → 27 |
| Two active copies | 273,976 → 283,120 | 268,296 → 279,800 | 5,680 → 3,320 | 32 → 28 |
| After both copies and refresh | 305,528 → 312,168 | 295,376 → 301,960 | 10,152 → 10,208 | 33 → 31 |
| AppWindow and nested transfer scenario | 271,448 → 278,088 | 267,816 → 274,552 | 3,632 → 3,536 | 30 → 31 |

Compare the cleanup row with the pre-transfer row for the same fixture.
The initial recursive copy has already loaded AsyncIO at that point.
The periodic desktop counters can differ slightly from the direct heap
samples as the guest runs.

All six samples gained free and contiguous memory. The 6,640-byte idle
gain consists of the reused initial stack (4,096), smaller RAM Disk
stack (2,048) and two shorter mounted-volume records (496). The largest
free block gained 6,424 bytes at idle, 11,504 during two concurrent
copies and 6,584 at cleanup. Free space outside the largest block grew
by 216 bytes at idle and 56 bytes at cleanup. During two active copies
it fell by 2,360 bytes. The sampling phase can vary between runs.

The additional RAM Disk merge sample showed 301,504 bytes free in 35
blocks. The largest was 288,048 bytes. No previous merge sample was
available for comparison.

The tests checked the live supervisor stack pointer against the published
range, the Exec checksum and the initial task stack against the original
boot record. The smallest leading zero region was 1,526 bytes for RAM
Disk, 2,354 for the initial task, 2,574 for the console, 2,605 for
Intuition refresh and 4,205 for the physical disk handler. These samples
are diagnostic. They cannot establish worst-case stack use or long-term
fragmentation.

The drawer tests checked the same page address across all four text
sort modes with both filters, including forward and reverse paging.
The disk swap test replaced the boot volume with a longer volume name
and checked that the RAM Disk remained visible.

### Timings

Starting the desktop took 593 emulator frames and returning to the CLI
took 114 frames in both builds. Recursive copying took 4,715 frames
compared with 4,709 previously. Restarting took 480 compared with 479.
These single runs include disk rotation and task scheduling.

## Coverage and limits

The paired-ROM suite ran 21 desktop cases, four trackdisk cases and
one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
There were 25 separate SDK binding cases and 12 layout, calendar and
registration cases. All 64 executions across 63 distinct cases passed.
The audit archive includes their TRX reports. Another 141 filesystem
geometry and buffer instruction tests and 27 Exec bootstrap tests
passed separately. The CopperFS
solution and sparse-storage replay have different fixture requirements
and are excluded from the CopperBench totals. Separate tests that need
expanded memory and original Workbench applications are outside this
512 KiB configuration.

- Boot probes crossed a track boundary with an odd data address,
  rejected overlap with the raw workspace and verified the committed
  prefix after a checksum failure. DD and HD write probes compared the
  entire exported floppy against the expected image. The HD test used
  a high-density DF0 with the same CPU and RAM configuration.
- The packaged floppy reached EndCLI and stayed active. An idle disk swap
  replaced the floppy icon while RAM Disk remained mounted. The drawer
  tests covered separate windows, placement, Snapshot, Leave Out, Put Away,
  CLI return and restart. Window Snapshot restored the moved and resized
  window, second page, Type order and Only Icons setting.
- Small lists ran through all four sort keys in both filters. A 37-file
  list exceeded the cache and traversed four pages in both directions.
  Snapshot listed 11 unreadable icons across two error pages, preserved
  the malformed data and successfully cleared the valid icon. Repeating
  Leave Out left one record for each of 13 selected files.
- Application and editing cases exercised WBStartup, PROGDIR, project
  DefaultTool, AppIcon, Tools, a live AppWindow drop and reply,
  comment and tool type editing through C:CopperInfo, drawer creation and rename, and Execute
  through both interpreters.
- Transfers covered same-volume moves with sidecars, Ctrl-drag copies,
  recursive copying, Trashcan creation and confirmed emptying. Shift+Delete
  prompted once for a populated drawer and removed it without a Trashcan.
  Repeated merges from floppy to RAM Disk exercised Rename, Skip and
  Replace with Apply to all. The final listing contained four items,
  including Item02.1 with its icon and Text.1.doc.
- Wait completed an 8,192-byte copy before returning to the ROM CLI.
  The test checked each byte of the copy on the FFS image. Stay restored
  a missing-library prompt, then Cancel Transfer dismissed it without
  quitting. Other cases covered Retry and Cancel Transfers and Quit.
- A WBStartup client held memory until 42,520 bytes remained available.
  The job stayed queued for 100 frames. Releasing 64 KiB via Tools started
  the worker with a 512-byte chunk. The second release returned the rest.
  The drawer showed the expected 1,301-byte copy.
- The combined scenario launched a windowed program after EndCLI, delivered
  a two-file AppWindow drop and collected its startup reply. With two drawers
  open, a nested and an independent copy both made progress. Cancelling the
  nested job left the other worker running. The test read all 8,192 bytes
  of the surviving copy from the resulting floppy and checked the pattern.
- The AsyncIO guest exercised all 15 calls, buffered I/O, append, packet
  hook cancellation, borrowed handles, wide seeks within Classic limits,
  rejection of an out-of-range seek, repeated peeks and RAM disk operations.

## Reproducing the checks

For the isolated audit build, use the five base revisions above and apply
each patch in Reports to its matching repository. For a checkout already
containing these changes, use the [boot guide](CopperBench.md) directly.
Run `tools/build_copperbench.ps1 -Verify` in CopperOS. To exercise the
optional interpreter, set `COPPERSTART_BENCH_SHELL` to the absolute path
of the packaged `Optional/L/CopperShell` and rerun with `-ReuseRom -Verify`.
Use the filter `AsyncIoBindingTests` in CopperSharp68k/Compiler.Tests.
In CopperStart/tests/CopperStart.Floppy.Native.Tests, use this filter
for the additional checks.

```text
FullyQualifiedName~CopperBenchLayoutTests|FullyQualifiedName~RegistrationBorrowsCallerObjectsAndRemovalFreesOnlyItsOwnRecord|FullyQualifiedName~CompiledClosedWorkbenchAppIconEntryReturnsNativeFailureWithoutAllocating
```

For the filesystem checks, run the same project with this filter.

```text
FullyQualifiedName~FileSystemGeometryInstructionTests|FullyQualifiedName~NativeFileSystemBufferInstructionTests
```

In CopperStart/tests/CopperStart.Exec.Tests, use this filter for the
additional bootstrap checks.

```text
FullyQualifiedName~CopperStart.Exec.Tests.BootstrapTests|FullyQualifiedName~CopperStart.Exec.Tests.CopperStartBootstrapTests
```

## Remaining qualification

This is an emulator development build. No original LoadWB, third-party
Workbench fixture set or MorphOS 3.20 runtime was supplied for side-by-side
testing. The 15 implemented vectors and passing SDK tests leave exact
return values and IoErr behavior on a reference system unverified.
The ROM implements a subset of icon.library.

Additional qualification includes physical hardware, sustained low-memory
operation, worst-case stack measurements, successful seeks beyond 4 GiB on a capable
handler, disk-full and delayed close faults, rollback fault injection,
same-volume merge cleanup with icons, read-only media and disk changes
during active transfers. The RAM handler stores comments, protection and
dates in memory. Concurrent writers and reserve exhaustion need further
stress testing.

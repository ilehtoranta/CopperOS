# CopperBench memory audit and verification on 18 December 2026

## Configuration and build

The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator. Isolated
checkouts used CopperOS `c3b41017`, CopperStart `67123b46`,
CopperSharp68k `3e7e2649`, CopperFS `b2e92ed0` and CopperScreen
`9cb8f486`. This build includes the CopperStart changes in the archive and
updated CopperOS documentation. The two banks use the CopperBench
profile and Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `5d2349693aa14febf651d888381438341c8262ab36f1e213e16e0a277f0b0e37` |
| Desktop ROM | 524,288 | `e9aa530e11f3b3979e8e3cbc71020c802a4052217074a12172852376cfd57b1f` |
| CopperBench.adf | 901,120 | `7b610ac10a809453bf5518e4ea89d10f02a2f8c6b055c729a407e801c96aaa1b` |

The compiler maps show 514,046 bytes in the reset image and 375,564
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

- **Desktop vectors.** Eight desktop services now share a ROM entry
  table sized for 142 Intuition slots. Exec still sees 267 writable
  six-byte jumps in Chip RAM. Each service keeps one four-byte dispatcher
  at the end of its private state. This removes unused reservations for
  icon.library, gadtools.library, workbench.library and timer.device.
  Intuition, Keymap, keyboard.device and console.device also avoid
  building per-vector code and allocating four separate return blocks.
  Graphics redirects still receive the graphics base in A6 and retain
  their own dispatch code.
- **Private state.** The icon, GadTools and timer bases each use 288
  bytes before the dispatcher, including 32 bytes for the public name.
  The larger services keep their existing state and offsets. Stack sizes,
  the stream buffers and icon cache limits are unchanged.
- **Verification.** At boot the test walks Exec's library and device
  lists, checks both base sizes and every jump destination, and checks
  the offset recorded by each unsupported vector.

## Measurements

The clean build at the revisions above supplied the baseline. Both
builds used the same compiler revision. The test walks the guest free
list and checks block bounds, coalescing, total bytes and bitmap geometry.
Values are in bytes except for the block count. Each pair shows
**previous → updated**. Outside counts free bytes outside the largest
contiguous block.

| Sampling point | Free | Largest block | Outside | Free blocks |
| --- | ---: | ---: | ---: | ---: |
| Packaged disk after EndCLI | 329,192 → 336,296 | 326,360 → 333,440 | 2,832 → 2,856 | 14 → 15 |
| Two open drawers after icon edits | 321,840 → 328,920 | 309,736 → 316,816 | 12,104 → 12,104 | 18 → 18 |
| Before queueing the two copies | 315,304 → 322,384 | 302,520 → 309,600 | 12,784 → 12,784 | 27 → 27 |
| Two active copies | 287,784 → 294,864 | 284,752 → 291,832 | 3,032 → 3,032 | 28 → 28 |
| After both copies and refresh | 315,240 → 322,320 | 302,816 → 309,896 | 12,424 → 12,424 | 30 → 30 |
| AppWindow and nested transfer scenario | 285,232 → 292,336 | 279,816 → 286,896 | 5,416 → 5,440 | 27 → 30 |
| RAM Disk merge | 304,576 → 311,656 | 300,120 → 307,200 | 4,456 → 4,456 | 30 → 30 |

At idle the desktop returned 7,104 bytes to Exec. The largest free block
grew by 7,080 bytes. An extra 24-byte free range accounts for the
difference. The combined workload also had 24 more free bytes outside
the largest block. With two active copies and after cleanup the amounts
outside the largest block stayed unchanged. The change saves resident
memory and removes four small tail allocations. The samples do not
show a general reduction in fragmentation.

The desktop bank uses 1,290 more bytes and the reset bank uses 66 more
bytes. The floppy image is byte-for-byte identical to the comparison
build. The smallest sampled leading zero regions in the cleared stacks
were 1,526 bytes across the console and RAM Disk handlers, 1,581 for
Intuition refresh, 3,181 for
the filesystem task and 2,350 for a transfer worker. The test requires
a 512-byte margin on the sampled paths.

### Timings

Starting the desktop took 591 emulator frames, returning to the CLI
took 114 and restarting took 480. The previous build took 592, 114
and 480 frames respectively. Recursive copying took 4,720 frames
compared with 4,718 previously. These single runs include disk rotation
and task scheduling. They do not establish worst-case latency, stack
use or long-term fragmentation.

## Coverage and limits

The paired-ROM suite ran 21 desktop cases, four trackdisk cases and
one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
The remaining 214 host checks covered SDK bindings (25), layout,
calendar and registration (12), filesystem geometry and buffers (141),
Exec bootstrap (27) and DOS process publication (9). All 241 executions
across 240 distinct cases passed with no skips. The audit archive
includes their TRX reports.
The CopperFS solution and sparse-storage replay require separate fixtures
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
- A WBStartup client held memory until 44,480 bytes remained available.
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
bootstrap and process publication checks.

```text
FullyQualifiedName~CopperStart.Exec.Tests.BootstrapTests|FullyQualifiedName~CopperStart.Exec.Tests.CopperStartBootstrapTests|FullyQualifiedName~CopperStart.Exec.Tests.DosProcessPublicationTests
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

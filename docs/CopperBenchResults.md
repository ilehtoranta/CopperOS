# CopperBench memory audit and verification on 17 December 2026

## Configuration and build

The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator. Isolated
checkouts used CopperOS `c118bdbf`, CopperStart `70a5926d`,
CopperSharp68k `3e7e2649`, CopperFS `b2e92ed0` and CopperScreen
`afea3503`. This build includes the CopperStart changes in the archive and
updated CopperOS documentation. The two banks use the CopperBench
profile and Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `3ed7640770a9ccbe6686ebff81229dc5cccf0db69204d2c6c7e3bdf90b0ea194` |
| Desktop ROM | 524,288 | `701373529e975c0929c7aba4ee6974dd700d9ddbdcf7ab08735ef614e472aba8` |
| CopperBench.adf | 901,120 | `7b610ac10a809453bf5518e4ea89d10f02a2f8c6b055c729a407e801c96aaa1b` |

The compiler maps show 513,980 bytes in the reset image and 374,274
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

- **Service stacks.** The Classic filesystem task uses 5 KiB instead
  of 6 KiB. The console and Intuition refresh tasks each use 2 KiB
  instead of 3 KiB. Each active transfer uses a 4 KiB stack instead of
  6 KiB. Nested copies already keep their traversal frames on the heap.
  These sizes apply only to the CopperBench profile. Application, desktop,
  CLI and supervisor stacks are unchanged.
- **Worker placement.** CopperBench allocates the process and stack from
  the high end when the entry point belongs to its desktop ROM bank and
  the launcher supplies a job pointer. The resident desktop supplies no
  job pointer. The test checks the live workers against the upper end of
  the largest free range.
- **Icon pages.** The outgoing page used to stay live while a second
  1,360-byte page was scanned. The drawer now stores the outgoing artwork
  in the cache and reuses the same page. Until the incoming rows reclaim
  their artwork, the cache can hold up to one extra page of entries.
  The desktop trims the cache to ten entries before loading missing icons.
  The test checks the page address in both directions, icon addresses,
  the cache limit and the absence of duplicate ownership.
- **Sorted drawers.** A scan can use 1,024 temporary bytes at the high
  end of the free list. The persistent copy holds just the populated
  rows. The 13-row and 12-row fixtures use 368 and 340 bytes respectively
  before alignment. The copy briefly overlaps the scan buffer. If memory
  is low or the copy fails, further page turns can rescan the disk.
- **Temporary allocations.** The desktop process tags, window specifications,
  parent lookup and raw icon file data now use the high end of memory.
  This keeps short-lived inputs separate from the process, windows and
  decoded icons allocated while those inputs are live.

## Measurements

The clean main build at the revisions above supplied the baseline.
The harness reads the guest Exec free list and checks bounds, coalescing,
the free byte sum and the live screen bitmap. All memory sizes are bytes.
Each pair shows **previous → updated**. Outside counts free bytes outside
the largest contiguous block.

| Sampling point | Free | Largest block | Outside | Free blocks |
| --- | ---: | ---: | ---: | ---: |
| Packaged disk after EndCLI | 326,120 → 329,192 | 323,288 → 326,360 | 2,832 → 2,832 | 17 → 14 |
| Two open drawers after icon edits | 318,768 → 321,840 | 306,792 → 309,736 | 11,976 → 12,104 | 21 → 18 |
| Before queueing the two copies | 312,096 → 315,304 | 299,400 → 302,520 | 12,696 → 12,784 | 27 → 27 |
| Two active copies | 283,120 → 287,784 | 279,800 → 284,752 | 3,320 → 3,032 | 28 → 28 |
| After both copies and refresh | 312,168 → 315,240 | 301,960 → 302,816 | 10,208 → 12,424 | 31 → 30 |
| AppWindow and nested transfer scenario | 278,088 → 285,232 | 274,552 → 279,816 | 3,536 → 5,416 | 31 → 27 |
| RAM Disk merge | 301,504 → 304,576 | 288,048 → 300,120 | 13,456 → 4,456 | 35 → 30 |

Total free memory and the largest free block increased at all seven
sampling points. The three smaller service stacks account for the full
3,072-byte gain at idle. Two active copies gained 4,952 contiguous bytes
and the RAM Disk merge gained 12,072. At cleanup the largest block gained
856 bytes while free space outside it increased by 2,216 bytes. The
combined scenario also had 1,880 more bytes outside its largest block.

An intermediate build left 20,664 bytes outside the largest block after
both copies. The free list contained a 13,040-byte hole spanning both
retired worker stacks below surviving Layers clip rectangles. Moving the
worker processes to the high end restored coalescing there and passed
the existing 16 KiB fragmentation check. Moving AsyncIO buffers as well
gave the same cleanup result but cost 4,496 contiguous bytes while both
workers were active. The final disk uses the original AsyncIO binary.

The smallest leading zero regions in the cleared stacks were 1,550 bytes
for the console, 1,581 for Intuition refresh, 3,181 for the filesystem
task and 2,350 for a transfer worker. The tests check the actual stack
bounds and require a 512-byte zero margin on sampled paths.
These observations cannot establish worst-case stack use or long-term
fragmentation.

### Timings

Starting the desktop took 592 emulator frames, returning to the CLI
took 114 and restarting took 480. The previous build took 593, 114
and 480 frames respectively. Recursive copying took 4,718 frames
compared with 4,715 previously. These single runs include disk rotation
and task scheduling.

## Coverage and limits

The paired-ROM suite ran 21 desktop cases, four trackdisk cases and
one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
There were 25 separate SDK binding cases and 12 layout, calendar and
registration cases. All 64 executions across 63 distinct cases passed.
The audit archive includes their TRX reports. Another 141 filesystem
geometry and buffer instruction tests and 27 Exec bootstrap tests
passed separately, along with nine DOS process publication tests.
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
- A WBStartup client held memory until 37,400 bytes remained available.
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

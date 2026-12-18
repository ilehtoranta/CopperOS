# CopperBench memory audit and verification on 18 December 2026

## Configuration and build

The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator. Isolated
checkouts used CopperOS `9ea5b721`, CopperStart `c748cf03`,
CopperSharp68k `9e9cf224`, CopperFS `b2e92ed0` and CopperScreen
`5f2cc141`. This build includes the CopperStart changes in the archive and
updated CopperOS documentation. The two banks use the CopperBench
profile and Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `e1cfb4ced15b6b931c13668e5994941220f4f4ed42992508c9b58325fff24649` |
| Desktop ROM | 524,288 | `26faade80bc6ac0c9ef3e923a95126c92c58a4af4e8f4c704efcc437731b7de6` |
| CopperBench.adf | 901,120 | `2890d6185ded01ce3dd43046c35cdb0d607c4a77b25b4883853456c8fec304df` |

The compiler maps show 494,246 bytes in the reset image and 369,194
bytes in the desktop image before linking 76,982 bytes of graphics.
Both report zero managed allocation sites. Guest Exec allocations are
measured below.

The original boot checksum passed. The filesystem verifier checked a
private copy with a normalized boot block. All four files matched their
inputs by hash. The minimal disk contains LoadWB (288 bytes), CopperInfo
(2,736 bytes), asyncio.library (6,880 bytes) and Startup-Sequence (16 bytes).
The optional command test used a separate floppy with CopperShell
(153,724 bytes) installed in L:.

## Allocation audit

The 640 × 256 PAL bitmap still has two bitplanes, 80 bytes per row and
four colours. It uses 40,960 bytes. No screen or stream buffer was reduced.

- **Window updates.** The previous build left 6,232 and 4,624 byte gaps
  after two copies. Seven live ClipRects separated those gaps. Four
  owned damage regions followed them. The guest memory dump showed
  temporary partition and pixel data in the freed ranges. CopperBench
  now allocates the clip partition, pixel plan and four scratch arrays
  from the high end of Chip RAM. Published rectangles and damage regions
  keep their normal placement. Allocation sizes, clearing, retirement
  and rollback rules are unchanged.
- **Selections.** The last 72 bytes of Chip RAM held three selected names
  after the copies. Drawer selections and manual positions can outlive
  workers. They now use the same end as the drawer. Select Contents
  takes its scan buffer from the temporary end.
- **Resident state.** The desktop keyboard base ends after the 768-byte
  keyboard state. The keymap base covers both tables, the resource,
  aliases and names. The console keeps 16 bytes at offset 256 for its
  name. The shared menu strip contains 31 commands and submenu entries
  plus one Tools paging slot. The test checks the installed base sizes,
  dispatcher pointers and all 267 vector slots.

## Measurements

The baseline used the previous clean CopperStart `3f49917d` build and
the same other four revisions. The updated build also includes the
intervening Utility change. Each pair shows **previous → updated**.
The test reads the guest Exec free list and checks bounds, coalescing,
total bytes and screen geometry. Values are bytes except for the block
count. Outside counts free bytes outside the largest contiguous block.

| Sampling point | Free | Largest block | Outside | Free blocks |
| --- | ---: | ---: | ---: | ---: |
| Packaged disk after EndCLI | 336,272 → 336,728 | 333,456 → 333,832 | 2,816 → 2,896 | 14 → 14 |
| Two open drawers after icon edits | 329,080 → 329,536 | 316,832 → 325,568 | 12,248 → 3,968 | 18 → 21 |
| Before queueing the two copies | 322,280 → 322,736 | 310,040 → 318,968 | 12,240 → 3,768 | 25 → 24 |
| Two active copies | 294,920 → 295,376 | 292,488 → 292,168 | 2,432 → 3,208 | 26 → 28 |
| After both copies and refresh | 322,376 → 322,832 | 306,056 → 314,728 | 16,320 → 8,104 | 27 → 28 |
| AppWindow and nested transfer scenario | 292,392 → 292,848 | 286,984 → 291,216 | 5,408 → 1,632 | 25 → 30 |
| RAM Disk merge | 311,712 → 312,168 | 307,272 → 307,896 | 4,440 → 4,272 | 27 → 28 |

After cleanup the largest block reached the top of Chip RAM and grew
by 8,672 bytes. The bytes outside it fell from 16,320 to 8,104 even
though the free list contained one more block. Repeating the transfer
case produced the same three readings. The test now requires less than
12 KiB outside the largest block with two drawers, before the copies
and after cleanup. It also checks the high end after cleanup.

The new post-transfer block starts at $33298 and extends to $80000
(exclusive). The largest remaining gap below it is 2,152 bytes. Live
ClipRects and damage records still occupy the area above that gap.
This measurement covers the two-copy fixture and does not prove that
other sequences will leave the same free space.

The largest block was 320 bytes smaller with both copies in progress.
At idle the desktop gained 456 free bytes, with 80 additional bytes
outside the largest block. The desktop ROM uses 40 more bytes. The
reset ROM and disk are byte-for-byte identical to the comparison build.

### Timings

Starting the desktop took 584 emulator frames, returning to the CLI
took 108 and restarting took 471. The previous build took 584, 107
and 471 frames respectively. Recursive copying took 4,681 frames
compared with 4,683 previously. These runs include disk rotation and
task scheduling. They do not establish worst-case latency, stack use
or long-term fragmentation.

## Coverage and limits

The paired-ROM suite ran 21 desktop cases, four trackdisk cases and
one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
The remaining 214 host checks covered SDK bindings (25), layout,
calendar and registration (12), filesystem geometry and buffers (141),
Exec bootstrap (27) and DOS process publication (9). All 241 executions
across 240 distinct cases passed with no skips. The audit archive
includes their TRX reports. A separate run of the CopperStart.Exec.Tests
Layers cases passed all 599 checks with `-p:CopperStartCopperBench=true`
and `--filter FullyQualifiedName~CopperStart.Exec.Tests.Layers`.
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
- A WBStartup client held memory until 44,936 bytes remained available.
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

For the 141 host filesystem checks, use a separate artifacts directory
and add `-p:CopperStartNativeSfsWrites=true` to the same test project
with the filter below. The default Classic project omits the write
queue exercised by the buffer probes. Keep the emulator build on
Classic OFS/FFS.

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

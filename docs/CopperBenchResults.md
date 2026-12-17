# CopperBench memory audit and verification on 17 December 2026

## Configuration and build

The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator. Isolated
checkouts used CopperOS `9e638a5e`, CopperStart `fd5aa4e6`,
CopperSharp68k `3e7e2649`, CopperFS `92189040` and CopperScreen
`9b0d8ab1`. The changes were applied to CopperStart, CopperFS and
CopperOS documentation. The two banks use the CopperBench profile
and Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `c5e53c254a76b39318ae9acf3885daf0891012b8051557f4f52d2c5d40680ff3` |
| Desktop ROM | 524,288 | `84e075a7ee9e9bc5f9367d7dbad15569ad079a572af790e85c7bff9614da9fb9` |
| CopperBench.adf | 901,120 | `40f1ac7057122f107f9820758c0dd801ce7aa7f28245ba670d67444491d1d1e4` |

The compiler maps show 513,560 bytes in the reset image and 373,942
bytes in the desktop image before linking 77,178 bytes of graphics.
Both report zero managed allocation sites. Guest Exec allocations are
measured below.

The original boot checksum passed. The filesystem verifier checked a
private copy with a normalized boot block. All four files matched their
inputs by hash. The minimal disk contains LoadWB (292 bytes), CopperInfo
(2,736 bytes), asyncio.library (6,940 bytes) and Startup-Sequence (16 bytes).
The optional command test used a separate floppy with CopperShell
(160,800 bytes) installed in L:.

## Allocation audit

The screen still uses two 640 × 256 PAL bitplanes with 80 bytes per row.
The bitmap occupies 40,960 bytes and supports four colours. Stack sizes
and stream buffer sizes are unchanged.

- **Floppy metadata cache.** CopperStart builds its native handler from
  CopperFS. With the CopperBench profile, mounts with 11 sectors per
  track and 512-byte blocks request eight optional metadata pages
  instead of 16. Each page costs 512 bytes plus a 20-byte header,
  rounded to 536 bytes. This saves 4,288 bytes when all pages fit.
  Track buffering and the DOS cache resizing interface are unchanged.
  Large working sets may need more metadata reads.
- **Process placement.** Previously the temporary 16 KiB library loader
  could leave a gap below the code it loaded. DOS now allocates ordinary
  child processes requesting at least 16 KiB of stack from the high end
  in this profile. Boot services and handlers keep their original policy.
  The threshold also affects applications with large stack requests.
- **Transfers.** A worker uses one mutable source path with space for
  the .info suffix. Each lookup restores the recorded length or writes
  the suffix there, including when a failed move needs rollback.
  A root allocation falls from 2,024 to 1,384 bytes after alignment.
  Nested levels still cost 624 bytes. Conflict renames reserve only the
  actual final path plus its terminator. The queued source and target
  names stay immutable.
- **Desktop scratch space.** Scan buffers, queue setup and dialogs use
  high memory and retry after cache eviction. CopperInfo decodes edited
  tool types directly from the form into a buffer sized to the input
  and terminator. It previously allocated another 4,096 bytes and
  copied the whole input before parsing. The original form remains
  available for retry on errors.

## Measurements

The previous build came from CopperOS `9e638a5e` and CopperStart
`fd5aa4e6`. Both runs used the same desktop fixtures. The harness read
the guest Exec free list, checked the bounds and sum against the memory
header and examined the live screen bitmap. All sizes below are bytes.
Each pair shows **previous → updated**. Outside counts free bytes outside
the largest contiguous block.

| Sampling point | Free | Largest block | Outside | Free blocks |
| --- | ---: | ---: | ---: | ---: |
| Packaged disk after EndCLI | 315,216 → 319,480 | 312,576 → 316,864 | 2,640 → 2,616 | 17 → 16 |
| Two open drawers after icon edits | 307,712 → 312,000 | 295,624 → 299,912 | 12,088 → 12,088 | 25 → 25 |
| Before queueing the two copies | 301,144 → 305,432 | 274,504 → 292,648 | 26,640 → 12,784 | 25 → 29 |
| Two active copies | 269,696 → 276,480 | 264,832 → 270,544 | 4,864 → 5,936 | 28 → 32 |
| After both copies and refresh | 301,240 → 305,528 | 274,456 → 295,376 | 26,784 → 10,152 | 31 → 33 |
| AppWindow and nested transfer scenario | 264,664 → 271,448 | 257,480 → 267,816 | 7,184 → 3,632 | 30 → 30 |

Compare the cleanup row with the pre-transfer row for the same fixture.
The initial recursive copy has already loaded AsyncIO at that point.
The periodic desktop counters can differ slightly from the direct heap
samples as the guest runs.

All six samples gained free and contiguous memory. After the two
transfers the largest block gained 20,920 bytes over the previous
build. The updated build had 2,728 more contiguous bytes at cleanup
than before queueing. The two-worker sample still had 1,072 more bytes
outside its largest block than its baseline. The number of free blocks
also increased at some points. These snapshots depend on scheduling
and do not establish worst-case fragmentation over a long session.

The tests reject adjacent free blocks and check that less than one
loader stack's worth of free memory lies outside the largest block
before queueing and after cleanup in this fixture. They also check
the first 512 bytes of the cleared 3 KiB and 6 KiB stacks. The smallest
leading zero region observed was 2,574 bytes for the console, 2,605
for Intuition refresh and 4,205 for the filesystem. Zero regions cannot
establish maximum stack depth.

### Timing trade-offs

Starting the desktop took 593 frames versus 594 previously. The recursive
copy took 4,715 frames versus 4,389 previously, a 7.4% increase.
Returning to the ROM CLI took 114 frames on both runs. Restarting the
desktop from the CLI took 480 frames versus 346. These runs include
floppy rotation, scheduling and cache misses. The measurements compare
the complete builds and do not isolate the effect of any one change.

## Coverage and limits

The paired-ROM suite ran 21 desktop cases, four trackdisk cases and
one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
There were 25 separate SDK binding cases and 12 layout, calendar and
registration cases. All 64 executions across 63 distinct cases passed.
The audit archive includes their TRX reports. Another 141 filesystem
geometry and buffer instruction tests passed separately. The CopperFS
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
- A WBStartup client held memory until 44,072 bytes remained available.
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

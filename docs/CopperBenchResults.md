# CopperBench memory audit and verification on 16 December 2026

## Configuration and build

The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator. Isolated
checkouts used CopperOS `90a104f8` and CopperStart `de207d56` with the
memory changes, CopperSharp68k `3e7e2649`, CopperFS `92189040` and
CopperScreen `9b0d8ab1`. The two banks use the CopperBench profile
and Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `114b552027e82df94a650423e85f458eb365dea334a19bda8f14200c5f7dfe07` |
| Desktop ROM | 524,288 | `8fd70525eb67ab3e5fbfb6f58ecfd1b0e0086e022723538d3ec1c665ad2dbb54` |
| CopperBench.adf | 901,120 | `512db535f7e21af8d667c43570338088ee688b56335540ced71581437dd6d515` |

The compiler maps show 513,454 bytes in the reset image and 373,784
bytes in the desktop image before linking 77,178 bytes of graphics.
Both report zero managed allocation sites. Guest Exec allocations are
measured below.

The original boot checksum passed. The filesystem verifier checked a
private copy with a normalized boot block. All four files matched their
inputs by hash. The minimal disk contains LoadWB (292 bytes), CopperInfo
(2,696 bytes), asyncio.library (6,940 bytes) and Startup-Sequence (16 bytes).
The optional command test used a separate floppy with CopperShell
(160,800 bytes) installed in L:.

## Allocation audit

The desktop still uses 640 × 256 PAL and four colours. The screen bitmap
has two 80-byte rows per scanline and uses 40,960 bytes. The fixed screen
allocation was left intact.

- **Floppy workspace.** The previous trackdisk driver allocated a 16,384-byte
  raw capture, a 5,632-byte decoded track and a second 5,632-byte track
  for CPU copies. The CopperBench build now copies between the request
  and the decoded track. DMA still uses the raw buffer. The device checks
  the complete request for overlap and address wrap before transferring.
  The CPU copy supports odd addresses and only publishes verified reads.
  An HD workspace also needs one fewer 11,264-byte track.
- **Service stacks.** The Classic filesystem stack changed from 8 to 6 KiB.
  The console and Intuition refresh stacks changed from 4 to 3 KiB each.
  These sizes apply to the CopperBench profile. Application, command,
  desktop and transfer stack sizes are unchanged.
- **Transient allocations.** The previous 8,216-byte Intuition stack for
  window operations could sit between longer-lived objects. It now comes
  from the high end of the Classic free list. Worker scratch buffers use
  the same policy. This keeps short-lived allocations together.
- **Drawer updates.** A refresh reuses the drawer's 1,360-byte page after
  acquiring its scan buffer. Stale artwork is freed directly, avoiding a
  round trip through the cache. Page turns retain their old sorting
  boundary and can still recover icons from the shared cache.
- **Directory walks.** Each worker maintains one 640-byte path. A child
  appends its component and restores the parent length on return.
  Per-child storage fell from 1,260 to 624 bytes, or 640 bytes saved
  after Classic alignment. The root workspace still rounds to 2,024 bytes.
  Each frame retains its own names, enumeration state and rollback flags.

## Measurements

The previous build came from CopperOS `90a104f8` and CopperStart
`de207d56`. Both runs used the same desktop fixtures. The harness read
the guest Exec free list, checked the bounds and sum against the memory
header and examined the live screen bitmap. All sizes below are bytes.
Each pair shows **previous → updated**. Outside counts free bytes outside
the largest contiguous block.

| Sampling point | Free | Largest block | Outside | Free blocks |
| --- | ---: | ---: | ---: | ---: |
| Packaged disk after EndCLI | 305,464 → 315,216 | 302,848 → 312,576 | 2,616 → 2,640 | 16 → 17 |
| Two open drawers after icon edits | 298,008 → 307,712 | 286,032 → 295,624 | 11,976 → 12,088 | 24 → 25 |
| Before queueing the two copies | 291,416 → 301,144 | 264,800 → 274,504 | 26,616 → 26,640 | 26 → 25 |
| Two active copies | 257,464 → 269,696 | 254,096 → 264,832 | 3,368 → 4,864 | 34 → 28 |
| After both copies and refresh | 291,512 → 301,240 | 256,344 → 274,456 | 35,168 → 26,784 | 32 → 31 |
| AppWindow and nested transfer scenario | 253,736 → 264,664 | 249,360 → 257,480 | 4,376 → 7,184 | 32 → 30 |

Compare the cleanup row with the pre-transfer row for the same fixture.
The initial recursive copy has already loaded AsyncIO at that point.
The periodic desktop counters can differ slightly from the direct heap
samples as the guest runs.

Idle free RAM increased by 9,752 bytes, including 9,728 bytes in the
largest block. After two copies and refresh, the largest block was 48
bytes smaller than before queueing, down from a loss of 8,456 bytes.
Total free memory finished 96 bytes above the pre-queue reading. The
cleanup sample still had 26,784 bytes outside the largest block.

Every sample gained contiguous space. Some active workloads also had
more free memory in smaller blocks. For example, the combined test had
2,808 more bytes outside its largest block while that block gained 8,120
bytes. Scheduler timing and the phase of each transfer affect these
snapshots. They do not measure worst-case fragmentation over a long run.

The tests checked the first 512 bytes of the cleared 3 KiB and 6 KiB
stacks at each sample. The smallest leading zero region observed was
2,574 bytes for the console, 2,605 for Intuition refresh and 4,205 for
the filesystem. Zero regions are a diagnostic and cannot establish the
worst-case depth of every call path.

The recursive copy took 4,389 frames compared with 4,408 previously.
Quit and restart took 114 and 346 frames. These are individual runs
including scheduling and disk timing.

## Coverage and limits

The paired-ROM suite ran 21 desktop cases, four trackdisk cases and
one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
There were 25 separate SDK binding cases and 12 layout, calendar and
registration cases. All 64 executions across 63 distinct cases passed.
The audit archive includes their TRX reports. Separate tests that need
expanded memory and original Workbench applications are outside this
512 KiB configuration.

- New boot probes crossed a track boundary with an odd data address,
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
  DefaultTool, AppIcon, Tools, a live AppWindow drop and reply, comment
  editing through C:CopperInfo, drawer creation and rename, and Execute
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
- A WBStartup client held memory until 39,784 bytes remained available.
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

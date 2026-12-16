# CopperBench memory audit and verification on 16 December 2026

## Configuration and build

The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator. Isolated
checkouts used CopperOS `48b24cb5` and CopperStart `5883fe31` with the
memory changes, CopperSharp68k `3e7e2649`, CopperFS `92189040` and
CopperScreen `9b0d8ab1`. The two banks use the CopperBench profile
and Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `3a00ff84b27b6077413672f074ca3d93f79d1368c6cb61c7ac910ef173a5da0b` |
| Desktop ROM | 524,288 | `80f71970c4ebf6593f63d1646279441c2f6b759ae4157e6545653da52c22a6de` |
| CopperBench.adf | 901,120 | `512db535f7e21af8d667c43570338088ee688b56335540ced71581437dd6d515` |

The compiler maps show 514,052 bytes in the reset image and 373,742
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

The desktop still uses 640 × 256 PAL and four colours. Its two 80-byte
rows per scanline cost 40,960 bytes for the screen pixels. Changing display
quality was unnecessary. The audit found the following sources of pressure.

- **Boot stack.** The previous bootstrap reserved 32 KiB and returned
  26 KiB during startup. The remaining 6 KiB at $76800–$77FFF kept the
  last 32 KiB separate. The CopperBench profile now uses the Classic
  reset stack at $7000–$7FFF in the low Exec reserve.
- **CLI.** The console bitmap and Copper list cost 16,032 bytes. The last
  console close releases them while the desktop owns input. A later open
  or a return to the ROM CLI recreates the display. The display, startup
  script workspace and temporary command stacks allocate from the high
  end so they can coalesce after EndCLI. The CLI command stack size is
  unchanged.
- **Library loading.** An idle loader previously retained its process and
  16 KiB stack. Requests now enter the queue under the same semaphore
  that protects retirement. An empty queue lets the CopperBench loader
  exit. The next disk miss can start another loader. Libraries continue
  to follow their own expunge rules.
- **Transfers.** Each worker stack is 6 KiB, down from 8 KiB. Directory
  traversal is iterative. Sharing four staging names across the walk
  saves 112 bytes per nested level. Below 128 KiB free, each new copy
  uses 512-byte chunks and two 1 KiB streams. This saves another 2,560
  bytes per active copy at the cost of more I/O calls. Above that
  threshold the normal 1 KiB chunk and two 2 KiB streams remain.
- **Artwork.** The ten-entry cache stores names at their actual length
  instead of reserving 108 bytes each. The 1 KiB sorted listing limit
  and rescan fallback remain in place.

## Measurements

The baseline is the previous packaged CopperBench review build from
16 December. Both builds ran the same scenarios in the lightweight A500
emulator. The harness read the guest Exec free list, checked the bounds
and sum against the memory header, and recorded the actual screen bitmap.
All figures below are bytes. Each pair shows **previous → updated**.
Outside counts all free bytes beyond the largest free block.

| Sampling point | Free | Largest block | Outside | Free blocks |
| --- | ---: | ---: | ---: | ---: |
| Packaged disk after EndCLI | 283,312 → 305,464 | 225,256 → 302,848 | 58,056 → 2,616 | 19 → 16 |
| Two open drawers after icon edits | 275,872 → 298,008 | 225,256 → 286,032 | 50,616 → 11,976 | 32 → 24 |
| Before queueing the two copies | 251,744 → 291,416 | 201,904 → 264,800 | 49,840 → 26,616 | 39 → 26 |
| Two active copies | 216,200 → 257,464 | 179,224 → 254,096 | 36,976 → 3,368 | 36 → 34 |
| After both copies and refresh | 251,944 → 291,512 | 179,224 → 256,344 | 72,720 → 35,168 | 35 → 32 |
| AppWindow and nested transfer scenario | 209,824 → 253,736 | 172,744 → 249,360 | 37,080 → 4,376 | 32 → 32 |

The drawer and transfer scenarios use separate floppy fixtures. Compare
the transfer cleanup row with the pre-transfer row for that same fixture.
These samples are taken at specific interaction points. The desktop's
periodic counters can differ slightly. The task dumps include the leading
zero bytes seen on each stack. They are a diagnostic snapshot and cannot
prove the maximum stack depth for every execution path.

After EndCLI, 99.1% of free RAM was in one block, up from 79.5%.
The largest block grew by 77,592 bytes. In the two-copy test an earlier
recursive copy had already loaded AsyncIO. Both transfer stacks had
4,734 leading zero bytes in the active sample. After both copies and
refresh there were 96 more free bytes than before queueing them. The
largest block shrank by 8,456 bytes, compared with 22,680 previously.
The free list remains fragmented even when total free memory recovers.
The test verifies that the idle loader task is gone after cleanup.

The artwork cache reused all nine icons on the return page.
The recursive copy took 4,408 emulator frames compared with 4,411
previously. Quit and restart stayed at 114 and 347 frames. These are
observations of individual runs and include disk and scheduler timing.

## Coverage and limits

The paired-ROM suite ran 21 desktop cases and one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
There were 25 separate SDK binding cases and 12 layout, calendar and
registration cases. All 60 executions across 59 distinct cases passed.
The audit archive includes their TRX reports. Separate tests that need
expanded memory and original Workbench applications are outside this
512 KiB configuration.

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
- A WBStartup client held memory until 38,248 bytes remained available.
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

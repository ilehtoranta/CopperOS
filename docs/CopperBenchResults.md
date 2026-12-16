# CopperBench verification on 16 December 2026

The [boot guide](CopperBench.md) describes the build and controls.
The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator.

## Build

The build used isolated copies of CopperOS `c885df54` and CopperStart
`8699f7e6` with the changes under review, CopperSharp68k `3e7e2649`,
CopperFS `92189040` and CopperScreen `9b0d8ab1`. The two banks were built
together using the CopperBench profile with Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `3c394861363ebea95569c92b132788adb67322ddf0904a8e0cb4d3d734461907` |
| Desktop ROM | 524,288 | `0775ee03baaf1c559ab3a04da700d0a225b87d37a366761c9cd5e8869e431492` |
| CopperBench.adf | 901,120 | `bef238ceadbba9d35f02e079ec3541aeb8a057037044442802c3743a3a865eca` |

The compiler maps report 513,630 bytes for the reset image and 371,096
bytes for the desktop before graphics linking. The linker added 77,178
bytes of graphics at $E6B000 and installed the desktop entry stub at
$E7F000. Both bank hashes match the manifest.

The original boot checksum passed. The filesystem verifier checked a
private copy with a normalized boot block. All four files matched the
inputs by hash. The minimal disk contains LoadWB (292 bytes), CopperInfo
(2,716 bytes), asyncio.library (6,712 bytes) and Startup-Sequence (16 bytes).
The optional Shell test used CopperShell (160,684 bytes) in L: on a
separate test disk, taken from the verified main build at these revisions.

## Memory and timing

| Workload | Free Chip RAM, bytes | Largest free block, bytes |
| --- | ---: | ---: |
| Packaged floppy after EndCLI | 283,448 | 225,256 |
| Two open drawers after icon edits | 275,968 | 225,256 |
| One active copy | 233,112 | 193,688 |
| Two file workers | 221,920 | 184,176 |
| After both jobs and refresh | 252,328 | 184,176 |
| Windowed application followed by nested and independent copies | 210,088 | 172,968 |

These are separate readings of the desktop's periodic memory counter.
The first disk library load starts a resident loader. Repeated idle
measurements would be needed to assess long-term memory use.
Quit reached the ROM CLI in 114 frames. Restart from that CLI took 347
frames. The combined workload left a 172,968-byte contiguous block,
1,048 bytes more than in the previous run. Idle memory was unchanged.
With one worker, the sample showed 2,744 fewer free bytes and a 232-byte
smaller contiguous block. These readings depend on the stage of each copy.

| Emulator observation | Previous main, frames | Review build, frames |
| --- | ---: | ---: |
| Next / previous page in basic Name view | 60 / 46 | 60 / 46 |
| Recursive drawer copy | 4,459 | 4,418 |
| First write in the nested copy | 1,666 | 1,551 |
| Queue independent job during nested copy | 814 | 745 |
| Wait for both workers to write after queueing | 1,574 | 1,496 |
| Complete cancellation after the menu action | 1,831 | 1,612 |

These are single observations from emulated floppy runs. Scheduling and disk
position can change individual results. Cancellation still waits for
outstanding I/O and cleanup.

## Test coverage

The paired-ROM suite ran 16 desktop cases and one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
There were 25 separate SDK binding cases and 11 host layout and registration
cases. All 54 executions across 53 distinct cases passed. The package
includes the individual test reports.

- The packaged floppy reached EndCLI and kept RAM Disk visible across
  ejection and replacement of DF0.
- Drawer tests exercised two independent windows, tied sort keys across
  ten-entry pages in both filters, icon cache reuse, placement, Snapshot,
  Leave Out, Put Away, CLI return and restart. Switching to Only Icons
  cleared the selection made by Select Contents. After moving and resizing
  Tools, Window Snapshot restored its origin (60, 30), size (544 by 216),
  second page, Type order and Only Icons setting on reopening.
- Application and editing tests exercised WBStartup and PROGDIR, AppIcon,
  Tools, a live AppWindow drop and reply, comment editing through
  C:CopperInfo, drawer creation and rename, and Execute through both interpreters.
- Transfer tests exercised same-volume moves with icons, Ctrl-drag copies,
  a numbered rename on conflict, nested copy, Trashcan creation and confirmed
  emptying, wrong-disk Retry, Cancel and Quit with a pending transfer.
- The combined scenario launched a windowed program after EndCLI, delivered
  a two-file AppWindow drop and collected its startup reply. With two drawers open,
  the nested and independent copies had written 4,096 and 1,024 bytes when
  the test observed both working. Cancelling the nested job left the other
  job running. The test read all 8,192 bytes of the surviving copy from
  the resulting FFS image and compared them with the expected pattern.
- The AsyncIO guest exercised all 15 calls, buffered I/O, append, packet
  hook cancellation, borrowed handles, wide seeks within Classic limits,
  rejection of an out-of-range seek and RAM disk operations. It checked
  repeated 600-byte peeks spanning the 512-byte buffers, a 700-byte peek on
  a borrowed handle, and the original DOS cursor after closing the stream.
- Snapshot reported 11 unreadable icons by name over two pages, preserved
  the malformed data and successfully cleared the valid icon's coordinates.
  Leave Out saved all 13 paths, with no duplicates after a second invocation.
  Both tests failed on the previous build.
- The cross-volume test dragged Tools from the boot floppy to RAM Disk,
  merged a second copy, and applied Rename to all file conflicts. It checked
  the source drawer and the four resulting entries, including the sidecar
  on Item02.1 and the preserved extension on Text.1.doc.

## Review changes

- Snapshot keeps an owned copy of each failure name and reason until the
  user closes the summary. If memory runs out it flags the incomplete list.
  Missing sidecars do not create errors or new icons.
- Leave Out resolves the directory once and updates .backdrop once for the
  group. Unrelated records and original line endings are preserved.
- Reopening or refreshing an icon view skips straight to the requested
  page during enumeration. It loads artwork only for that page. If the
  page disappeared it rescans for the last available page.
- A transfer worker shares one icon path across the directory walk.
  The root frame grows by six bytes to fit the suffix. Each additional
  level shrinks from 2,012 to 1,372 bytes. A plain copy to an unoccupied
  name probes one staging name instead of four. Renaming a conflict reuses
  the captured directory path.
- AsyncIO peeks that fit within the current buffer and the next completed
  read no longer rewind. Larger requests can still need a seekable handler.
  Failed attempts to rewind read-ahead retain the unread buffer contents.

## Reproducing the checks

Use the five sibling checkouts and revisions above. The review archive
includes a patch in Reports for each modified repository. Apply each patch
to its corresponding base checkout before building. Run the command in
[the boot guide](CopperBench.md) for the emulator suite. For the optional
command test, set `COPPERSTART_BENCH_SHELL` to the absolute path of the
packaged `Optional/L/CopperShell` and rerun with `-ReuseRom -Verify`.
The SDK test filter is `AsyncIoBindingTests` in CopperSharp68k/Compiler.Tests.
The layout and registration report lists the exact host test names in
CopperStart/tests/CopperStart.Floppy.Native.Tests.

## Remaining qualification

This is a development build. No original LoadWB, third-party Workbench
fixture set or reference MorphOS 3.20 runtime was supplied for side-by-side
testing. The library version and passing SDK tests describe the implemented
interface. They do not establish matching return values and IoErr in every
case. The ROM implements a subset of icon.library.

Additional qualification includes physical hardware, forced low-memory
queueing, extended soak and stack measurements, successful seeks beyond
4 GiB on a capable handler, disk-full and delayed close faults, rollback
fault injection, more merge and Apply to all combinations, and changes of
media during active transfers. The RAM handler stores comments,
protection and dates in memory. Concurrent writers, reserve exhaustion
and sustained use near the 512 KiB limit still need stress testing.

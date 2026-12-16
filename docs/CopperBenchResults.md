# CopperBench verification on 16 December 2026

The [boot guide](CopperBench.md) describes the build and controls.
The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator.

## Build

The build used isolated copies of CopperOS `99d0119b` and CopperStart
`7aa1b1d7` with the changes under review, CopperSharp68k `3e7e2649`,
CopperFS `92189040` and CopperScreen `9b0d8ab1`. The two banks were built
together using the CopperBench profile with Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `3c394861363ebea95569c92b132788adb67322ddf0904a8e0cb4d3d734461907` |
| Desktop ROM | 524,288 | `2c7f674e3a856bf52d1afedce77e1abd6ecce2376f93b10686be509f0353eefe` |
| CopperBench.adf | 901,120 | `ef4ceb1763a31a6d55d031b89f25e4e12b463b0183d5506d73fe57c6478e585d` |

The compiler maps report 513,630 bytes for the reset image and 369,720
bytes for the desktop before graphics linking. The linker added 77,178
bytes of graphics at $E6B000 and installed the desktop entry stub at
$E7F000. Both bank hashes match the manifest.

The original boot checksum passed. The filesystem verifier checked a
private copy with a normalized boot block. All four files matched the
inputs by hash. The minimal disk contains LoadWB (292 bytes), CopperInfo
(2,716 bytes), asyncio.library (6,484 bytes) and Startup-Sequence (16 bytes).
The optional Shell test installed CopperShell (160,684 bytes) in L: on a
separate test disk.

## Memory and timing

| Workload | Free Chip RAM, bytes | Largest free block, bytes |
| --- | ---: | ---: |
| Packaged floppy after EndCLI | 283,448 | 225,256 |
| Two open drawers after icon edits | 275,968 | 225,256 |
| One active copy | 235,856 | 193,920 |
| Two file workers | 219,680 | 182,248 |
| After both jobs and refresh | 252,560 | 184,496 |
| Windowed application followed by nested and independent copies | 208,848 | 171,920 |

These are separate readings of the desktop's periodic memory counter.
The first disk library load starts a resident loader. Repeated idle
measurements would be needed to assess long-term memory use.
Quit reached the ROM CLI in 114 frames. Restart from that CLI took 347
frames. The combined workload left a 171,920-byte contiguous block,
2,088 bytes less than in the previous run. The idle reading increased by
48 bytes. The two-worker reading varies with the stage of each transfer.

| Emulator observation | Previous main, frames | Review build, frames |
| --- | ---: | ---: |
| Next / previous page in basic Name view | 59 / 45 | 60 / 46 |
| Recursive drawer copy | 4,627 | 4,459 |
| First write in the nested copy | 1,952 | 1,666 |
| Queue independent job during nested copy | 1,147 | 814 |
| Wait for both workers to write after queueing | 1,667 | 1,574 |
| Complete cancellation after the menu action | 4,318 | 1,831 |

These are single observations from emulated floppy runs. The combined test
now drops two files before starting the copies. Scheduling and disk position
can change individual results. Cancellation still waits for outstanding I/O
and cleanup.

## Test coverage

The paired-ROM suite ran 13 desktop cases and one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
There were 25 separate SDK binding cases and 11 host layout and registration
cases. The package includes the individual test reports.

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
  rejection of an out-of-range seek and RAM disk operations. The old ROM
  failed the filename check at stage 20. The revised test also checks DOS
  comments, protection, dates, a protected deletion, a 16 KiB append and
  backward seeks. It repeats a small peek and peeks across a buffer boundary.

## Review changes

- The RAM handler now returns packet names and comments as counted strings
  for DOS conversion. Append allocates additional 512-byte blocks in advance
  and caches a cursor per open handle, avoiding a copy of the old file on
  every growth.
- Small AsyncIO peeks use buffered data directly. Reads that span buffers
  still use a rewind. A failed seek preserves the DOS error across read-ahead.
- Duplicate-in-place shares one directory lock and path. Nested transfers
  reuse the parent path. Workers check source identity on the lock they use
  and give cancellation cleanup priority.
- Drawer refresh invalidates that drawer's cached artwork. A copy to a
  different drawer leaves the source view intact. Sorted scans move indices
  in existing page storage and reorder the retained rows once per scan.
  This reduced record copying without speeding up the small floppy fixture.
  The first Name page traversal took 438 frames forward and 424 back,
  compared with 437 and 423. The review fixture also has a drawer icon.
- AppWindow, AppIcon and Tools use the same selected-name message builder.
  The two-file guest check covers AppWindow. The other registration tests
  exercise activation and removal.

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

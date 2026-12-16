# CopperBench verification on 16 December 2026

The [boot guide](CopperBench.md) describes the build and controls.
The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator.

## Build

The build used isolated copies of CopperOS `7a6be6c7` and CopperStart
`b2269053` with the changes under review, CopperSharp68k `3e7e2649`,
CopperFS `92189040` and CopperScreen `9b0d8ab1`. The two banks were built
together using the CopperBench profile with Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `c039e56716c29b824e425b8d8b35204db63e9a2fb384f60597b739cba7c79458` |
| Desktop ROM | 524,288 | `d46bdb1e3e19fb1df825bc435339a6fae889b6da1845fddf5a6db94655631782` |
| CopperBench.adf | 901,120 | `b476acfec19e67c973bfabecb7a9416343de559651cde69b1c0378fb20ae1944` |

The compiler maps report 512,920 bytes for the reset image and 368,148
bytes for the desktop before graphics linking. The linker added 77,178
bytes of graphics at $E6B000 and installed the desktop entry stub at
$E7F000. Both bank hashes match the manifest.

The original boot checksum passed. The filesystem verifier checked a
private copy with a normalized boot block. All four files matched the
inputs by hash. The minimal disk contains LoadWB (292 bytes), CopperInfo
(2,680 bytes), asyncio.library (6,276 bytes) and Startup-Sequence (16 bytes).
The optional Shell test installed CopperShell (160,684 bytes) in L: on a
separate test disk.

## Memory and timing

| Workload | Free Chip RAM, bytes | Largest free block, bytes |
| --- | ---: | ---: |
| Packaged floppy after EndCLI | 283,400 | 225,208 |
| Two open drawers after icon edits | 275,920 | 225,208 |
| One active copy | 235,728 | 194,080 |
| Two file workers | 223,360 | 179,680 |
| After both jobs and refresh | 252,720 | 179,680 |
| Windowed application followed by nested and independent copies | 211,144 | 174,008 |

These are separate readings of the desktop's periodic memory counter.
The first disk library load starts a resident loader. Repeated idle
measurements would be needed to assess long-term memory use.
Forward and reverse Name paging in the basic drawer test took 59 and
45 guest frames. Quit reached the ROM CLI in 114 frames. Restart from
that CLI took 347 frames.

## Test coverage

The paired-ROM suite ran 13 desktop cases and one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
There were 25 separate SDK binding cases and 11 host layout and registration
cases. The package includes the individual test reports.

- The packaged floppy reached EndCLI and kept RAM Disk visible across
  ejection and replacement of DF0.
- Drawer tests exercised two independent windows, tied sort keys across
  ten-entry pages in both filters, icon cache reuse, placement, Snapshot,
  Leave Out, Put Away, CLI return and restart.
- Application and editing tests exercised WBStartup and PROGDIR, AppIcon,
  Tools, a live AppWindow drop and reply, comment editing through
  C:CopperInfo, drawer creation and rename, and Execute through both interpreters.
- Transfer tests exercised same-volume moves with icons, Ctrl-drag copies,
  a numbered rename on conflict, nested copy, Trashcan creation and confirmed
  emptying, wrong-disk Retry, Cancel and Quit with a pending transfer.
- The combined scenario launched a windowed program after EndCLI, delivered
  an AppWindow drop and collected its startup reply. With two drawers open,
  the nested and independent copies had written 5,120 and 1,024 bytes when
  the test observed both working. Cancelling the nested job left the other
  job running. The test read all 8,192 bytes of the surviving copy from
  the resulting FFS image and compared them with the expected pattern.
  Queuing the second job still took 1,147 emulated frames and cancellation
  took 4,318 frames after the menu action. Floppy latency remains significant.
- The AsyncIO guest exercised all 15 calls, buffered I/O, append, packet
  hook cancellation, borrowed handles, wide seeks within Classic limits,
  rejection of an out-of-range seek and RAM disk operations.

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
media during active transfers. The RAM handler supports basic file and
drawer operations and lacks full metadata editing.

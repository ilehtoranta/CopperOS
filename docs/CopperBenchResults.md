# CopperBench verification on 16 December 2026

## Configuration and build

The target was a PAL OCS A500 with a 68000, 524,288 bytes of Chip RAM,
zero Slow RAM and zero Fast RAM in the lightweight emulator. Isolated
checkouts used CopperOS `67c6d129` and CopperStart `03943287` with the
review changes, CopperSharp68k `3e7e2649`, CopperFS `92189040` and
CopperScreen `9b0d8ab1`. The two banks use the CopperBench profile
and Classic OFS/FFS.

| Image | Bytes | SHA-256 |
| --- | ---: | --- |
| Reset ROM | 524,288 | `3c394861363ebea95569c92b132788adb67322ddf0904a8e0cb4d3d734461907` |
| Desktop ROM | 524,288 | `31bdb062076dc47a87f87f862b325aab82907b4cc295846a2ea64249e1355b60` |
| CopperBench.adf | 901,120 | `a5fb0beaa361baa43ed665e6dbc434ca44b2093be5489cc779554d9aa9b7ce19` |

The compiler maps show 513,630 bytes for the reset image and 372,106
bytes for the desktop before graphics linking. The reset ROM was identical
to the previous build. The desktop grew by 1,010 bytes. The linker added
77,178 bytes of graphics at $E6B000 and installed the entry stub at $E7F000.

The original boot checksum passed. The filesystem verifier checked a
private copy with a normalized boot block. All four files matched their
inputs by hash. The minimal disk contains LoadWB (292 bytes), CopperInfo
(2,672 bytes), asyncio.library (6,940 bytes) and Startup-Sequence (16 bytes).
The optional command test used a separate floppy with CopperShell
(160,684 bytes) installed in L:.

## Review findings and changes

- A transfer requester previously took focus without a menu. The missing
  library test could no longer reach Quit. Transfer prompts now provide a
  Workbench menu. Cancelling from the menu also closes a cancelled worker's
  request before reclaiming its job.
- Retiring the outgoing icon page evicted artwork needed by the incoming
  page. The old ROM reused seven of nine available images. The updated
  code reused all nine by claiming those images before adding the outgoing
  page to the cache.
- A sorted page turn previously enumerated the whole directory and looked
  up each required sidecar. A complete multi-page list of filtered names
  and keys can now use a 1 KiB buffer per drawer. This is optional above
  64 KiB free. Reclaiming the buffer, exceeding its capacity or failing
  to allocate it leaves the bounded forward and reverse scans available.
- Select Contents now builds the new selection separately. It searches
  only the existing manual positions for matches. This removes the
  quadratic search through previously selected names in a default drawer.
- Date view and Information now read DOS days directly. Converting
  to 32-bit seconds first wrapped dates beyond the seconds limit. Host
  tests check January, March and December boundaries for every year from
  1978 through 9999. Decimal formatting uses one division per digit.
- AsyncIO line readers now scan contiguous bytes and update the cursor
  per span. Guest checks cover a line longer than the output field,
  newlines at the start of the next buffer, a final unterminated line
  and end-of-file handling.

## Memory and timing

| Workload | Free Chip RAM, bytes | Largest free block, bytes |
| --- | ---: | ---: |
| Packaged floppy after EndCLI | 283,448 | 225,256 |
| Two open drawers after icon edits | 275,968 | 225,256 |
| One active copy | 232,888 | 193,464 |
| Two file workers | 221,696 | 179,224 |
| After both jobs and refresh | 252,104 | 179,224 |
| Windowed application followed by nested and independent copies | 212,368 | 174,992 |

Idle memory and the two-drawer readings were unchanged. The combined
workload had a 2,024-byte larger contiguous block. The separate two-worker
sample had 224 fewer free bytes and a 4,952-byte smaller largest block.
These periodic readings depend on the stage of each copy and allocation
order. In the AsyncIO probe the first library open reduced free memory
from 254,808 to 230,432 bytes, including the resident loader. The first
stream reduced it from 229,032 to 227,344 bytes.

| Emulator observation | Previous build, frames | Review build, frames |
| --- | ---: | ---: |
| Next / previous page in basic Name view | 60 / 46 | 31 / 18 |
| Sorted next page across all views and filters | 435–438 | 31–32 |
| Sorted previous page across all views and filters | 420–424 | 16–18 |
| Recursive drawer copy | 4,418 | 4,411 |
| First write in the nested copy | 1,551 | 1,555 |
| Wait for both workers to write after queueing | 1,496 | 1,499 |
| Complete cancellation after the menu action | 1,612 | 1,494 |
| Quit to CLI / restart | 114 / 347 | 114 / 347 |

Frame counts measure the emulator test from input to the observed state
change. They include scheduling and disk position effects. The sorted
case uses the same 13 files as the previous build with an additional
icon round trip before the sort tests. Each range covers eight page
changes, one per sort key and filter combination.

## Coverage and limits

The paired-ROM suite ran 21 desktop cases and one compiled AsyncIO guest.
The Execute case also ran a second time with the optional CopperShell.
There were 25 separate SDK binding cases and 12 layout, calendar and
registration cases. All 60 executions across 59 distinct cases passed.
The review archive includes their TRX reports.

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
- A WBStartup client held memory until 40,656 bytes remained available.
  The job stayed queued for 100 frames. After release via Tools, the worker
  copied the file and the drawer showed the expected 1,301-byte result.
- The combined scenario launched a windowed program after EndCLI, delivered
  a two-file AppWindow drop and collected its startup reply. With two drawers
  open, a nested and an independent copy both made progress. Cancelling the
  nested job left the other worker running. The test read all 8,192 bytes
  of the surviving copy from the resulting floppy and checked the pattern.
- The AsyncIO guest exercised all 15 calls, buffered I/O, append, packet
  hook cancellation, borrowed handles, wide seeks within Classic limits,
  rejection of an out-of-range seek, repeated peeks and RAM disk operations.

## Reproducing the checks

For the isolated review build, use the five base revisions above and apply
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
operation, stack measurements, successful seeks beyond 4 GiB on a capable
handler, disk-full and delayed close faults, rollback fault injection,
same-volume merge cleanup with icons, read-only media and disk changes
during active transfers. The RAM handler stores comments, protection and
dates in memory. Concurrent writers and reserve exhaustion need further
stress testing.

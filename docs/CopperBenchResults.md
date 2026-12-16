# CopperBench 68000 development build

The target is a PAL OCS machine with one 68000, 524,288 bytes of Chip RAM,
no Slow or Fast RAM and two 524,288-byte ROM banks. Measurements come from
the CopperScreen lightweight A500 emulator. Use [the boot guide](CopperBench.md)
for the ROM addresses and desktop controls.

## Memory

| Emulated workload | Free Chip RAM, bytes | Largest free block, bytes |
| --- | ---: | ---: |
| Packaged floppy, idle after EndCLI | 289,328 | 231,208 |
| Parent and child open, after icon edits | 281,928 | 231,208 |
| One active copy | 239,912 | 204,064 |
| Two concurrent copies | 226,704 | 190,168 |
| After both jobs and listing refresh | 258,792 | 214,576 |

The desktop periodically samples Exec memory. These are point readings.
Other workloads can yield different values. The idle reading
in the earlier drawer prototype was 289,392 bytes. Separate synthetic
floppies exercise the interaction tests. The packaged floppy contains only
the two disk programs and Startup-Sequence.

The first open of asyncio.library changed free memory from 262,696 to
239,024 bytes, a cost of 23,672 bytes including the resident DOS
loader and any other activity during the call. With the previous 64 KiB
loader stack the observed cost was 72,824 bytes. CopperBench uses 16 KiB
for this worker, recovering 49,152 bytes. Other profiles retain their previous stack size.

Opening the first 1,024-byte test stream changed free memory from
237,624 to 235,936 bytes. The stream itself requests a 200-byte
header and two 512-byte buffers. This excludes the DOS file handle and
reply port. Desktop copies request two 1,024-byte buffers per stream and
open a source and destination stream. The loader remains available after
the last transfer.

## ROM and disk

| Component | Bytes |
| --- | ---: |
| Reset ROM | 524,288 |
| Desktop extension ROM | 524,288 |
| FFS boot floppy | 901,120 |
| C/LoadWB including version tag | 292 |
| Libs/asyncio.library | 6,232 |

The largest contiguous padding run in the reset bank measures 15,388
bytes. The extension has 35,646 bytes of padding before graphics and
49,798 bytes between graphics and the fixed stub. These gaps are
measured from the linked images and cannot be treated as one continuous
allocation. The compiler map reports zero fatal machine fault sites
for the desktop extension and 46 for the reset bank. These are
static compiler diagnostics. The reset count was also 46 before the
removable-media integration.

## Test coverage

- 11 paired-ROM tests passed. The packaged image booted from DF0,
  ended the startup CLI and displayed the desktop. Ejecting the boot floppy removed its icon. Inserting a different FFS floppy made its volume appear without user input.
- The fixture disks exercised independent drawers, sorted forward and
  reverse paging, icon filtering, a cache hit, placement, Snapshot,
  Leave Out, Put Away, parent closure, Quit and restart from the ROM CLI.
- The tests launched a project, checked WBStartup arguments and PROGDIR,
  delivered AppIcon and Tools events, edited a comment, created and
  renamed a drawer and executed a disk command.
- The transfer tests exercised a same-volume drag with a sidecar, numbered
  duplicate names, recursive copy, concurrent jobs, Trashcan, the missing
  library requester and Quit with cancellation.
- A compiled guest exercised the 15 public asyncio.library functions,
  including packet callbacks, buffer boundaries, a borrowed DOS handle
  and a wide seek rejected by Classic FFS. All 25 SDK binding cases passed.
- Separate desktop fixture tests passed for configuration exchange and
  absolute, relative and bare project tool paths. Layout and AppWindow
  instruction tests ran separately from the paired-ROM suite.

The two-drawer test took 57 emulated frames to advance a sorted
page and 44 to go back. Quit reached the ROM CLI in 108
frames. Typing loadwb restarted the desktop in 325 frames.
These measure guest state transitions, and exclude physical input latency.

## Reproduce

From CopperOS with the sibling projects listed in the boot guide, run

```powershell
.\tools\build_copperbench.ps1 -Verify
dotnet test ..\CopperSharp68k\Compiler.Tests -c Release --filter FullyQualifiedName~AsyncIoBindingTests
```

The build verifies the ROM hashes, the original boot checksum and the
filesystem on a private copy with a normalized boot block. See
`CopperBench.verify.json` for the file checksums and layout. The release ZIP also
includes SHA256SUMS, the guest test summary and two emulator screenshots.

## Remaining checks and limitations

Physical 68000 hardware, an original LoadWB, optional CopperShell and
behavioral equivalence with MorphOS 3.20 remain unverified. The
64-bit seek register convention is a 68000 adaptation. Reference-only
tests require external software. The media test covers DF0. The suite did not measure cold versus warm
artwork reads or force a cache eviction under memory pressure. Swaps during
writes, all cross-volume and Ctrl-drag combinations, failed Snapshot summaries, power loss during
replacement, the complete conflict matrix and long-running memory
pressure still need testing on disposable media.

The Information editor remains in ROM with transient form buffers.
The boot disk ships without CopperShell. Selection and icon snapshots
operate on the visible page of ten entries. See the boot guide for
editor limits, recovery filenames and .backdrop handling.

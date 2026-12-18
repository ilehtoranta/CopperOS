# CopperBench for the 68000

This development build runs on the Classic 512 KiB Chip RAM configuration.
Use a scratch copy of the floppy for file operations. Keep the two ROM banks
from the same build together.

## Build and boot

Use sibling checkouts of CopperOS, CopperStart, CopperSharp68k, CopperFS and
CopperScreen. The build uses PowerShell, .NET 10 and Python 3.

```powershell
.\tools\build_copperbench.ps1 -Verify
```

The output directory defaults to `artifacts/copperbench/68000`.
Use `-Python` to select the interpreter or `-OutputDirectory` to place the
artifacts elsewhere. `-ReuseRom` checks the existing bank hashes against
the build manifest before updating just the disk programs and floppy.
Rebuild both banks after edits in CopperStart.

| File | Use |
| --- | --- |
| CopperStart-DiskBoot.rom | Reset ROM at $F80000 |
| CopperStart-DesktopExtension.rom | Desktop ROM at $E00000 |
| CopperBench.adf | Classic FFS floppy in DF0 |
| C/LoadWB | C# launcher that waits for the desktop startup reply |
| C/CopperInfo | On-demand Information editor |
| Libs/asyncio.library | Disk-loaded C# stream library |
| CopperBench.verify.json | Boot block and filesystem check results |

Use PAL OCS, a 68000 and 512 KiB of Chip RAM with no expansion.
CopperBench uses a 640 × 256 desktop with four colours. Its two 80-byte
rows per scanline use 40 KiB of Chip RAM across both bitplanes. The
startup script runs `C:LoadWB` followed by `EndCLI`. Select Workbench → Quit
to return to the ROM CLI. Type `loadwb` to start the desktop again.

## Use the desktop

Double-click a volume to browse it. A drawer opens in a separate window.
Opening a directory already on screen brings its window forward. Use the
left and right arrows or the footer controls for pages. Backspace opens
the parent. Escape closes a drawer. Drag a drawer by its title bar or
resize it from the lower-right corner. Release the mouse button to apply
the change. The minimum size is 520 by 208 pixels.

Hold the right mouse button to open the menu bar. Move to a command
and release the button.

* **Workbench** offers About, Quit, Execute Command, Next Transfer, Cancel
  Transfer and Empty Trash. Execute Command uses the ROM interpreter by
  default. When L:CopperShell is installed, Tab selects it for this command.
  Output goes to NIL. Use the CLI for interactive commands.
* **Window** includes Open Parent, Close, Update, Show, View By, Clean Up,
  Snapshot, New Drawer and Select Contents. The default is All Files in icon
  view. Name, Date, Size and Type views sort across pages. Small multi-page
  lists reuse the names and sort keys from the first scan. Choose Update
  after another application changes the drawer. Only Icons requires an
  existing sidecar.
* **Icons** offers Open, Snapshot, Unsnapshot, Leave Out, Put Away, Rename,
  Information, Copy and Delete. Tab switches fields, Backspace edits the end,
  Return saves and Escape cancels. Information accepts a numeric DOS protection
  mask, decimal stack size and tool types separated by a vertical bar.
  Escape a literal bar as `\|` and a backslash as `\\`.
  Icon fields require an existing decodable .info file.
* **Tools** lists registered application commands in groups of 17. Use More
  tools and First tools to switch pages.

Use Shift to extend a selection or drag a box around icons. Select Contents
includes matching items on other pages. Changing Show clears the selection
and keeps manual positions. Dropping a group on an application window or
icon sends the dragged name first and the other selected names after it.
Drag in a drawer to place an icon. Snapshot writes the position to the
existing .info file. Window Snapshot stores geometry and page offset when
DrawerData is present. Extended DrawerData can also store the view and
visibility mode. When some icons fail to save, use Previous and Next in
the error window, or the arrow keys, to see names and reasons across pages.
Missing .info files are skipped. A low-memory warning identifies an
incomplete error list.

Leave Out adds every selected item, including those on other pages, to
the volume's .backdrop file in one update. Repeating the command keeps
one entry per path. A write failure leaves new shortcuts available for the
current session.
Put Away removes the shortcut without deleting the original object.
A failed disk update keeps the existing shortcut.

Drag to another drawer window to move on the same volume or copy between
volumes. Hold Ctrl to force a copy. Icons → Copy duplicates in place.
Delete moves the selection to the volume's Trashcan. First use creates
a drawer with a Garbage icon. CopperBench refuses conflicting objects.
Shift+Delete permanently removes the selection after confirmation.
Select a volume or use its drawer and choose Empty Trash to confirm removal
of the contents. Drag an item out of the Trashcan to restore it.

File conflicts offer Replace, Rename, Skip and Cancel. Apply to all covers
the selection that started the transfer. Rename numbers files before the
extension, as in `Picture.1.iff`, reserving room for any icon suffix.
Drawer conflicts offer Merge, an editable Rename and Cancel. The bottom line shows the
current transfer and its progress. Next Transfer cycles through pending
operations. Cancel Transfer stops the displayed selection. The Workbench
menu remains available when a transfer prompt has focus. Wait lets all
jobs finish before returning to the CLI. Cancel Transfers and Quit keeps
finished files and exits after cleanup. Stay returns to the desktop and
restores any unanswered transfer prompt.

## Implementation and limits

The ROM desktop lives in CopperStart under
`native/CopperStart.DesktopProviders`. The public name is workbench.library.
CopperBench uses the Classic reset stack in low memory. Exec reports
that stack separately from the initial task's 4 KiB user stack. DOS
reuses the reserved user stack after the boot block returns when its
identity and bounds still match the bootstrap record. CopperStart
allocates the boot interpreter workspace, temporary command stacks and
console display from the high end of memory. EndCLI releases the display
once the desktop owns input and the last console handle closes. The ROM
CLI allocates a display again on return. Intuition uses the high end of
the free list for temporary window stacks. The Classic filesystem task
uses 5 KiB. The console, Intuition refresh service and RAM Disk handler
each use 2 KiB. The desktop process keeps its 6,000-byte stack.

Eight CopperBench services share a ROM table for native calls. Their
public jump vectors remain writable in Chip RAM for Exec SetFunction.
Each library or device keeps its state and a four-byte dispatcher pointer.
The separate graphics redirects still use their own code because the
caller passes the graphics base. The [memory audit](CopperBenchResults.md)
compares total and contiguous Chip RAM before and after the change.

During a window update, Layers uses the high end of memory for the
temporary clip partition, pixel plan and scratch rectangles. Published
ClipRects and damage regions use the low end. Drawer selections and
manual positions also stay at the low end, so the high end can coalesce
after worker stacks and scan buffers are released.

The floppy driver keeps a raw DMA buffer and one decoded track. The
CPU copies verified sectors directly between that track and the caller's
buffer. This saves 5,632 bytes on a double-density drive. The Classic
filesystem still caches a full track. On 11-sector tracks with 512-byte
blocks the CopperBench profile starts with eight extra metadata buffers,
saving another 4,288 bytes per such mount. Other geometries start with
16. DOS can adjust this cache after mounting.

A DOS process owns the windows, icon cache, application reply ports and
transfer queue. Each transfer has a separate DOS process, locks, stream
buffers and reply ports. Completion releases the worker's library reference.
Multi-page text views retain only the populated rows of a filtered list,
up to 1 KiB of names, types, sizes and dates. The scan uses a temporary
1 KiB buffer when memory permits. If the rows overflow it or the exact
copy cannot be allocated, paging rescans from the previous boundary.
Update, view and filter changes invalidate the list. Closing the window,
changing media or memory pressure releases it.

Each drawer reuses its 1,360-byte page across view and filter changes,
updates and page turns. Sorted turns preserve one boundary row in the
scan buffer. For icon turns, the cache temporarily holds the outgoing
artwork too. The new page claims matching icons before the desktop
trims the cache to ten entries and reads missing artwork. An explicit
Update discards stale artwork. Cache keys use variable-length names.
Drawer scans, window specifications, icon file input, queued path lookups
and dialog forms use the high end of the free list. The Information
editor sizes its decoding buffer to the escaped text and releases it after each save attempt. Mounted volumes
reserve space for the actual DOS name. Each desktop shortcut uses a
152-byte record, plus the path and any loaded icon artwork.

Queued work waits for sufficient total and contiguous memory. Active jobs
reserve source and destination trees. Workers check DOS volume identities
and the original file key before processing queued work or retrying the
library load. Each worker uses a 4 KiB stack. Below 128 KiB free, a new
copy uses 512-byte chunks and two 1 KiB streams. Otherwise it uses 1 KiB
chunks and two 2 KiB streams. The worker process, stack and scratch buffers use
the high end of memory. Nested drawers share a source path and temporary
staging names. The same buffer holds the .info name while handling an
icon. A worker restores the parent path when leaving a directory. Only
the final name of a conflict rename needs an extra reservation.

CopperBench's DOS profile allocates tagged child processes requesting
at least 16 KiB of stack from the high end. This includes the disk library
loader, whose 16 KiB stack can then be reclaimed above the loaded code.
The loader exits when its queue empties. Loaded libraries retain their own
open and expunge behavior. CopperStart polls DF0 from the Classic handler.
CopperBench reads the resulting DOS volume list roughly once per second.
RAM Disk is available independently of CopperShell.
Temporary copies are staged in the destination directory. A failed
replacement attempts to restore the previous file. A disk fault during a
rename can leave recovery files with a .cb- prefix. Inspect them before
retrying. Snapshot uses CB-new.info and CB-old.info for the same purpose.

CopperOS builds the stream library from `src/Libraries/asyncio.library`.
The SDK has 15 public calls. The 68000 adaptation of SeekAsync64 uses
D0/D1 for the signed offset and return value, and D2 for the origin.
It uses the 64-bit seek packet where available. Handles borrowed from DOS
retain their DOS cursor and use the DOS stream calls. The Classic volume
format limits the file sizes available to the tests.

RAM Disk supports DOS comments, protection flags and file dates. It grows
files in 512-byte blocks, so a large append needs space for the new blocks
and their links. RAM Disk contents disappear on reset.

The interactive test suite uses real compiled 68000 code on the lightweight
A500 emulator. It does not establish hardware or full MorphOS equivalence.
The ROM icon service implements a subset of icon.library. Pages hold ten
entries. The desktop tracks selection and manual positions across pages.
Large backdrop edits require enough free memory to preserve the original.
The editor loads C:CopperInfo for reading and saving properties and releases
it on close. It preserves unsupported Tool Types lists when editing other
fields. Editable lists must fit in 4 KiB of escaped text and 256 entries.
The optional CopperShell is distributed separately from the minimal disk.
See [the validation record](CopperBenchResults.md) for tested configurations
and remaining compatibility checks.

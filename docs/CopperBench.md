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
| Libs/asyncio.library | Disk-loaded C# stream library |
| CopperBench.verify.json | Boot block and filesystem check results |

Use PAL OCS, a 68000 and 512 KiB of Chip RAM with no expansion. The
startup script runs `C:LoadWB` followed by `EndCLI`. Select Workbench → Quit
to return to the ROM CLI. Type `loadwb` to start the desktop again.

## Use the desktop

Double-click a volume to browse it. A drawer opens in a separate window.
Opening a directory already on screen brings its window forward. Use the
left and right arrows or the footer controls for pages. Backspace opens
the parent. Escape closes a drawer.

Hold the right mouse button to open the menu bar. Move to a command
and release the button.

* **Workbench** offers About, Quit, Execute Command, Next Transfer and Cancel Transfer.
  Execute Command uses DOS Execute and the ROM CLI fallback. Command output
  goes to NIL. Use the CLI for interactive commands.
* **Window** includes Open Parent, Close, Update, Show, View By, Clean Up,
  Snapshot, New Drawer and Select Contents. The default is All Files in icon
  view. Name, Date, Size and Type views sort across pages by rescanning the
  directory. Only Icons requires an existing sidecar.
* **Icons** offers Open, Snapshot, Unsnapshot, Leave Out, Put Away, Rename,
  Information, Copy and Delete. Tab switches fields, Backspace edits the end,
  Return saves and Escape cancels. Information accepts a numeric DOS protection
  mask, decimal stack size and tool types separated by a vertical bar.
  Icon fields require an existing decodable .info file.
* **Tools** contains commands registered by applications.

Drag in a drawer to place an icon. Snapshot writes the position to the
existing .info file. Window Snapshot stores geometry and page offset when
DrawerData is present. Extended DrawerData can also store the view and
visibility mode. A failed icon batch lists read and replacement errors together.
Leave Out adds a volume-relative line to .backdrop.
A write failure leaves the shortcut available for the current session.
Put Away removes the shortcut without deleting the original object.

Drag to another drawer window to move on the same volume or copy between
volumes. Hold Ctrl to force a copy. Icons → Copy duplicates in place.
Delete moves the selection to the Trashcan in the volume root. Shift+Delete
asks for confirmation before permanent removal. Conflicts pause the affected
worker. File conflicts offer Replace, Rename, Skip and Cancel. Apply to all
lasts for that worker. Drawer conflicts offer Merge, Rename and Cancel.
A numbered rename keeps the file extension. The bottom line shows the
current transfer and its progress. Next Transfer cycles through pending
operations. Cancel Transfer acts on the displayed job. Quit offers Wait,
Cancel Transfers and Quit, or Stay.

## Implementation and limits

The ROM desktop lives in CopperStart under
`native/CopperStart.DesktopProviders`. The public name is workbench.library.
A DOS process owns the windows, icon cache, application reply ports and
transfer queue. Each transfer has a separate DOS process, locks, stream
buffers and reply ports. Completion releases the worker's library reference.
The first disk library load starts a resident loader with a 16 KiB stack
in the CopperBench profile. CopperStart polls DF0 from the Classic handler.
CopperBench reads the resulting DOS volume list roughly once per second.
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

The interactive test suite uses real compiled 68000 code on the lightweight
A500 emulator. It does not establish hardware or full MorphOS equivalence.
The ROM icon service implements the subset used by this desktop. Pages
hold ten entries. Selection, free placement and icon snapshots are currently
page-local. The backdrop editor declines to rewrite files over 8 KiB.
Longer tool type lists and values containing the editor separator are kept
unchanged. A renamed or moved left-out item may need to be put away and
left out again. The Information editor is part of the ROM. Its editing
buffers are allocated when the window opens and freed on close. The
packaged floppy does not include CopperShell or a shell selector.

"""Build the small Classic FFS CopperBench development boot disk."""
import argparse
import json
from pathlib import Path

from build_system_image import Disk, verify


def build(loadwb, asyncio=None, information=None):
    if loadwb[:4] != b'\x00\x00\x03\xf3':
        raise ValueError('LoadWB must be an Amiga HUNK executable')
    disk = Disk()
    commands = disk.directory(disk.root, 'C')
    scripts = disk.directory(disk.root, 'S')
    disk.file(commands, 'C/LoadWB', loadwb)
    if information is not None:
        if information[:4] != b'\x00\x00\x03\xf3':
            raise ValueError('CopperInfo must be an Amiga HUNK executable')
        disk.file(commands, 'C/CopperInfo', information)
    disk.file(scripts, 'S/Startup-Sequence', b'C:LoadWB\nEndCLI\n')
    if asyncio is not None:
        libs = disk.directory(disk.root, 'Libs')
        disk.file(libs, 'Libs/asyncio.library', asyncio)
    image = disk.finish()
    return image, verify(image, disk.files)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--loadwb', type=Path, required=True)
    parser.add_argument('--asyncio', type=Path)
    parser.add_argument('--information', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    image, report = build(args.loadwb.read_bytes(), args.asyncio.read_bytes() if args.asyncio else None,
                          args.information.read_bytes() if args.information else None)
    args.output.parent.mkdir(exist_ok=True, parents=True)
    args.output.write_bytes(image)
    args.output.with_suffix('.verify.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    main()

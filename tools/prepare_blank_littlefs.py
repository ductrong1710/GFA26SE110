"""Create an empty filesystem image OFFLINE; never connect to or flash a board."""
import argparse
from pathlib import Path
import subprocess
import tempfile


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--mklittlefs', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists():
        parser.error('Output exists; choose a new path. No existing image is overwritten.')
    if not args.output.parent.is_dir():
        parser.error('Output parent directory must already exist.')
    # Exact pinned eagle.flash.4m1m.ld geometry; not a generic board formatter.
    with tempfile.TemporaryDirectory(prefix='smartfarm-empty-fs-') as directory:
        subprocess.run([str(args.mklittlefs.resolve()), '-c', directory, '-b', '8192',
                        '-p', '256', '-s', str(0xFA000), str(args.output.resolve())], check=True)
    print('Created empty LittleFS image for pinned 4MB/1MB NodeMCU layout only.')
    print('No board was accessed. Never flash this over an established device filesystem.')


if __name__ == '__main__':
    main()

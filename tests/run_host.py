"""Compile/run portable production logic; no board or simulated hardware claims."""
from pathlib import Path
import os
import subprocess

ROOT = Path(__file__).resolve().parents[1]
GCC = Path.home() / '.platformio/packages/toolchain-gccmingw32/bin/g++.exe'
os.environ['PATH'] = str(GCC.parent) + os.pathsep + os.environ['PATH']
BUILD = ROOT / 'tests/host/build'
BUILD.mkdir(exist_ok=True)
for source in sorted((ROOT / 'tests/host').glob('*_test.cpp')):
    target = BUILD / (source.stem + '.exe')
    extra = [str(ROOT / 'src/storage/MeasurementQueue.cpp')] if source.stem == 'queue_test' else []
    if source.stem == 'time_test': extra = [str(ROOT / 'src/time/TimeManager.cpp')]
    flags = []
    if source.stem.startswith('driver_'):
        extra = [str(p) for p in sorted((ROOT / 'src/drivers').rglob('*.cpp'))]
        extra += [str(ROOT / 'src/protocol/DriverManifest.cpp'), str(ROOT / 'src/sensors/SensorManager.cpp'), str(ROOT / 'tests/host/stubs/Hardware.cpp')]
        flags = ['-I' + str(ROOT / 'tests/host/stubs')]
    if source.stem == 'driver_api_test':
        extra += [str(ROOT / path) for path in ['src/network/ApiServer.cpp',
                  'src/storage/MeasurementQueue.cpp', 'src/time/TimeManager.cpp']]
    modes = ['true', 'false'] if source.stem.startswith('driver_') else [None]
    for mode in modes:
        output = target if mode is None else BUILD / (source.stem + ('_demo' if mode == 'true' else '_physical') + '.exe')
        subprocess.run([str(GCC), '-std=c++17', '-Wall', '-Wextra', '-Werror', *flags,
                    *(['-DDEMO_MODE=' + mode] if mode else []),
                    '-I' + str(ROOT / 'include'), '-I' + str(ROOT / 'src'),
                    '-I' + str(ROOT / '.pio/libdeps/nodemcuv2/ArduinoJson/src'),
                    str(source), *extra, '-o', str(output)], check=True)
        subprocess.run([str(output)], check=True)
        print('PASS:', output.name, flush=True)

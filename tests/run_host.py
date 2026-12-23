"""Compile/run portable production logic; no board or simulated hardware claims."""
from pathlib import Path
import os
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
GCC = Path.home() / '.platformio/packages/toolchain-gccmingw32/bin/g++.exe'
os.environ['PATH'] = str(GCC.parent) + os.pathsep + os.environ['PATH']
BUILD = ROOT / 'tests/host/build'
BUILD.mkdir(exist_ok=True)
BEARSSL = Path.home() / '.platformio/packages/framework-arduinoespressif8266/tools/sdk/ssl/bearssl'
crypto_objects = []
sources = ['hash/sha2small.c', 'mac/hmac.c', 'codec/dec32be.c', 'codec/enc32be.c']
if len(sys.argv) == 1 or 'wireless_test' in sys.argv:
    sources += ['codec/ccopy.c', 'ec/ec_c25519_m15.c', 'hash/ghash_ctmul32.c', 'aead/gcm.c', 'kdf/hkdf.c',
                'symcipher/aes_ct.c', 'symcipher/aes_ct_enc.c', 'symcipher/aes_ct_ctr.c']
for relative in sources:
    source = BEARSSL / 'src' / relative
    output = BUILD / (source.stem + '.o')
    subprocess.run([str(GCC.with_name('gcc.exe')), '-std=c99', '-O2',
                    '-I' + str(ROOT / 'tests/host/stubs'),
                    '-I' + str(BEARSSL / 'inc'), '-I' + str(BEARSSL / 'src'),
                    '-c', str(source), '-o', str(output)], check=True)
    crypto_objects.append(str(output))
for source in sorted((ROOT / 'tests/host').glob('*_test.cpp')):
    if len(sys.argv) > 1 and source.stem not in sys.argv[1:]:
        continue
    # Avoid Windows legacy installer-name detection for an ordinary host test.
    target = BUILD / (('portal_test' if source.stem == 'setup_portal_test' else source.stem) + '.exe')
    extra = [str(ROOT / 'src/storage/MeasurementQueue.cpp')] if source.stem == 'queue_test' else []
    if source.stem == 'time_test': extra = [str(ROOT / 'src/time/TimeManager.cpp')]
    flags = []
    driver_test = source.stem.startswith(('driver_', 'provisioning_')) or source.stem == 'runtime_settings_test'
    if driver_test:
        extra = [str(p) for p in sorted((ROOT / 'src/drivers').rglob('*.cpp'))]
        extra += [str(ROOT / 'src/protocol/DriverManifest.cpp'), str(ROOT / 'src/sensors/SensorManager.cpp'), str(ROOT / 'tests/host/stubs/Hardware.cpp')]
        flags = ['-I' + str(ROOT / 'tests/host/stubs')]
    if source.stem in ('driver_api_test', 'provisioning_api_test', 'runtime_settings_test'):
        extra += [str(ROOT / path) for path in ['src/network/ApiServer.cpp', 'src/settings/DeviceSettings.cpp',
                  'src/storage/MeasurementQueue.cpp', 'src/time/TimeManager.cpp']]
    if source.stem.startswith('provisioning_') or source.stem in ('driver_api_test', 'runtime_settings_test'):
        extra += [str(ROOT / 'src/provisioning/ConfigurationManager.cpp'), *crypto_objects]
        flags += ['-I' + str(BEARSSL / 'inc')]
    if source.stem in ('device_settings_test', 'setup_portal_test'):
        extra += [str(ROOT / 'src/settings/DeviceSettings.cpp')]
    if source.stem == 'setup_portal_test':
        extra += [str(ROOT / 'src/setup/SetupPortal.cpp'), str(ROOT / 'tests/host/stubs/Hardware.cpp')]
        flags += ['-I' + str(ROOT / 'tests/host/stubs')]
    if source.stem == 'wireless_test':
        extra += [str(ROOT / name) for name in ['src/setup/SetupPortal.cpp', 'src/setup/WirelessSetup.cpp',
                  'src/settings/DeviceSettings.cpp', 'tests/host/stubs/Hardware.cpp']]
        extra += crypto_objects
        # This peer also runs from the Pi project's Python environment without MinGW on PATH.
        flags += ['-static', '-I' + str(BEARSSL / 'inc')]
    if source.stem == 'wifi_runtime_test':
        extra += [str(ROOT / 'src/network/WiFiManager.cpp'), str(ROOT / 'tests/host/stubs/Hardware.cpp')]
    modes = ['true', 'false'] if driver_test else [None]
    for mode in modes:
        output = target if mode is None else BUILD / (source.stem + ('_demo' if mode == 'true' else '_physical') + '.exe')
        subprocess.run([str(GCC), '-std=c++17', '-Wall', '-Wextra', '-Werror', *flags,
                    '-DSMARTFARM_HOST_TEST_LEGACY_SETTINGS', '-I' + str(ROOT / 'tests/host/stubs'),
                    *(['-DDEMO_MODE=' + mode] if mode else []),
                    '-I' + str(ROOT / 'include'), '-I' + str(ROOT / 'src'),
                    '-I' + str(ROOT / '.pio/libdeps/nodemcuv2/ArduinoJson/src'),
                    str(source), *extra, '-o', str(output)], check=True)
        subprocess.run([str(output)], check=True)
        print('PASS:', output.name, flush=True)

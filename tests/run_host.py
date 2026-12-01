"""Compile real firmware parser/session/protocol code on Windows, no device I/O."""
import hashlib, hmac, json, os
from pathlib import Path
import shutil, subprocess
root=Path(__file__).resolve().parents[1]
compiler=shutil.which('g++') or str(Path.home()/'.platformio/packages/toolchain-gccmingw32/bin/g++.exe')
includes=root/'.pio/libdeps/esp32dev/ArduinoJson/src'
if not includes.exists():raise SystemExit('Run pio run -e esp32dev first to install ArduinoJson')
build=root/'.tools/host';build.mkdir(parents=True,exist_ok=True)
env=os.environ | {'PATH':str(Path(compiler).parent)+os.pathsep+os.environ['PATH']}
for name in ('core_tests','protocol_probe','transmitter_tests'):
    exe=build/(name+'.exe')
    sources=['src/GpsReader.cpp','src/Protocol.cpp','src/DeviceHealth.cpp']
    if name=='transmitter_tests':sources+=['src/GpsTransmitter.cpp','src/WiFiManager.cpp']
    subprocess.run([compiler,'-std=c++11','-Wall','-Wextra','-Iinclude','-Itests/host','-I'+str(includes),
        *sources,'tests/'+name+'.cpp','-lbcrypt','-o',str(exe)],cwd=root,env=env,check=True)
    if name!='protocol_probe':subprocess.run([str(exe)],env=env,check=True)
probe=build/'protocol_probe.exe'
rows=subprocess.check_output([str(probe)],env=env,text=True).splitlines()
vectors=[]
key='test-only-gps-key-0123456789abcdef'
for row in rows:
    packet=json.loads(row); signature=packet.pop('signature')
    kind=packet['type'];payload=packet.get('nmea','') if kind!='health' else '1,0,-62'
    canonical='\n'.join(['GPSUDP1',kind,packet['deviceId'],packet['bootId'],packet['sessionId'],str(packet['sequence']),str(packet['uptimeMs']),payload])
    expected=hmac.new(key.encode(),canonical.encode(),hashlib.sha256).hexdigest()
    assert signature==expected,(kind,signature,expected)
    vectors.append(dict(packet=packet,canonical=canonical,signature=signature))
    if kind=='challenge':
        assert subprocess.run([str(probe),'challenge'],input=row,text=True,env=env).returncode==0
        for bad in (row.replace('"version":1','"version":1,"version":1'),row.replace(signature,'0'*64),row+'x',row.replace('"sequence":102','"sequence":true')):
            assert subprocess.run([str(probe),'challenge'],input=bad,text=True,env=env).returncode==1
fixture={'secret':key,'vectors':vectors}
path=root/'tests/protocol-vectors.json'
if path.exists():assert json.loads(path.read_text())==fixture,'Vectors changed unexpectedly'
else:path.write_text(json.dumps(fixture,indent=2)+'\n')
print('4 cross-language HMAC/canonical vectors and challenge rejection checks passed')

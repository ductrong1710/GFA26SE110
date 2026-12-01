#include "Protocol.h"
#include <cstdio>
#include <cstring>
int main(int argc,char** argv) {
    const char* key="test-only-gps-key-0123456789abcdef";
    if(argc==2 && !strcmp(argv[1],"challenge")) {
        char line[769]; if(!fgets(line,sizeof(line),stdin))return 2;
        Protocol::Challenge result;
        return Protocol::challenge(line,strlen(line),key,result) ? 0 : 1;
    }
    const char* kinds[]={"hello","challenge","gps","health"};
    for(const char* kind:kinds) {
        Protocol::Packet p(kind,"UAV-GPS-01","11111111111111111111111111111111",
            !strcmp(kind,"hello")?"":"22222222222222222222222222222222",102,102000);
        p.nmea="$GPGSV,1,1,00*79"; p.gpsConnected=true;p.gpsFix=false;p.wifiRssi=-62;
        char encoded[769]; if(!Protocol::encode(p,key,encoded,sizeof(encoded)))return 3;
        puts(encoded);
    }
}

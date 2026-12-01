#include "GpsReader.h"
#include "Protocol.h"
#include "DeviceHealth.h"
#include <cassert>
#include <cstdio>
#include <cstring>
#include <string>

static std::string sentence(const char* body) {
    unsigned sum=0; for (const char* p=body; *p; ++p) sum ^= unsigned(*p);
    char suffix[5]; snprintf(suffix,sizeof(suffix),"*%02X",sum);
    return std::string("$")+body+suffix;
}
static bool feed(GpsReader& r, const std::string& text, uint32_t now) {
    bool done=false; for(char ch:text) done=r.feed(ch,now)||done; return done;
}
int main() {
    GpsReader r;
    const auto gga=sentence("GPGGA,123519,4807.038,N,01131.000,E,1,08,0.9,545.4,M,46.9,M,,");
    const auto rmc=sentence("GNRMC,123519,A,4807.038,N,01131.000,E,0,0,011226,,,A");
    assert(!feed(r,gga,100)); assert(feed(r,"\r\n",100));
    assert(std::string(r.sentence())==gga);
    assert(r.connected(100)); assert(!r.hasFix(100));
    assert(feed(r,rmc+"\n",101)); assert(r.hasFix(101));
    assert(!feed(r,sentence("GPVTG,0.0,T,,M,0.0,N,0.0,K,A")+"\n",102));
    assert(r.hasFix(102));
    const auto nextGga=sentence("GPGGA,123520,4807.038,N,01131.000,E,1,08,0.9,545.4,M,46.9,M,,");
    assert(feed(r,nextGga+"\n",1100)); assert(r.hasFix(1100));
    assert(!feed(r,sentence("GPGGA,123520")+"\n",1101));
    assert(!r.connected(4100)); assert(!r.hasFix(4100));
    assert(!feed(r,"$GPGGA,garbage*00\n",4100)); assert(!r.hasFix(4100));
    assert(!feed(r,std::string("$")+std::string(300,'X')+"\n",4200));
    assert(feed(r,gga+"\n",4300));
    assert(feed(r,sentence("GNRMC,123519,V,,,,,,,011226,,,N")+"\n",4301));
    assert(!r.hasFix(4301));
    assert(feed(r,sentence("GPGSV,1,1,00")+"\n",4302));
    assert(!feed(r,gga.substr(0,12),4400)); r.tick(7000);
    assert(!feed(r,gga.substr(12)+"\n",7000));
    assert(feed(r,gga+"\n",7100));
    assert(!feed(r,"$GPXXX,1*52\n",7101));
    assert(!feed(r,gga+"\rX\n",7200));

    Session s; s.reset("0123456789abcdef0123456789abcdef");
    assert(!s.ready()); assert(s.helloDue(0));
    s.sentHello(1,0,0); assert(!s.helloDue(1999)); assert(s.helloDue(2000));
    assert(!s.accept("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",2,0,1));
    assert(!s.accept("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",1,0,3000));
    assert(s.accept("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",1,0,2999));
    assert(s.ready()); assert(!s.helloDue(32998)); assert(s.helloDue(32999));
    s.sentHello(2,33000,33000); assert(s.ready());
    assert(s.accept("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",2,33000,33001));
    s.disconnect(); assert(!s.ready()); assert(s.helloDue(33002));
    assert(!s.accept("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",2,33000,33003));
    s.reset("0123456789abcdef0123456789abcdef");
    s.sentHello(3,0,0xfffffff0u);
    assert(s.accept("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",3,0,20));

    RetrySchedule retry; assert(retry.due(0)); retry.attempt(0);
    assert(!retry.due(1999)); assert(retry.due(2000)); retry.attempt(2000);
    assert(!retry.due(5999)); assert(retry.due(6000));
    retry.connected(); assert(retry.due(7000));
    DeviceHealth health; health.received(r,10100); assert(!health.gpsConnected); assert(!health.gpsFix);
    assert(validConfiguration("Pi-Gateway","password123","UAV-GPS-01","test-secret-not-production-0123456789"));
    assert(!validConfiguration("CHANGE_ME","CHANGE_ME","UAV-GPS-01","CHANGE_ME"));
    assert(!validConfiguration("ap","password123","bad\nid","test-secret-not-production-0123456789"));
    puts("core parsing/session/backoff/health checks passed");
}

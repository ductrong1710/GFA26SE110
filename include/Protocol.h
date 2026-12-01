#pragma once
#include "Config.h"
#include <stddef.h>
#include <stdint.h>

namespace Protocol {
struct Packet {
    const char* type;
    const char* deviceId;
    const char* bootId;
    const char* sessionId;
    uint32_t sequence;
    uint64_t uptimeMs;
    const char* nmea = "";
    bool gpsConnected = false, gpsFix = false;
    int wifiRssi = -127;
    Packet(const char* t,const char* d,const char* b,const char* s,uint32_t q,uint64_t u)
        :type(t),deviceId(d),bootId(b),sessionId(s),sequence(q),uptimeMs(u) {}
};
struct Challenge {
    char deviceId[33]={},bootId[33]={},sessionId[33]={},signature[65]={};
    uint32_t sequence=0;
    uint64_t uptimeMs=0;
};
bool hexId(const char* text,size_t length);
bool canonical(const Packet& p,char* out,size_t capacity);
bool sign(const Packet& p,const char* secret,char signature[65]);
bool encode(const Packet& p,const char* secret,char* out,size_t capacity);
bool challenge(const char* data,size_t length,const char* secret,Challenge& result);
}
bool validConfiguration(const char* ssid,const char* password,const char* id,const char* secret);
class Session {
public:
    void reset(const char* boot);
    void disconnect();
    bool ready() const { return session_[0]!=0; }
    bool helloDue(uint32_t now) const;
    void sentHello(uint32_t sequence,uint64_t uptime,uint32_t now);
    bool accept(const char* session,uint32_t sequence,uint64_t uptime,uint32_t now);
    const char* boot() const { return boot_; }
    const char* id() const { return session_; }
private:
    char boot_[33]={},session_[33]={};
    bool pending_=false;
    uint32_t helloSequence_=0,helloAt_=0,acceptedAt_=0;
    uint64_t helloUptime_=0;
};

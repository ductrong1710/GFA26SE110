#include "Protocol.h"
#include <ArduinoJson.h>
#include <mbedtls/md.h>
#include <cstdio>
#include <cstring>
#include <cstdlib>

namespace {
bool deviceId(const char* s) {
    const size_t n=strlen(s); if(!n || n>32) return false;
    for(size_t i=0;i<n;++i)
        if(!((s[i]>='A'&&s[i]<='Z')||(s[i]>='a'&&s[i]<='z')||
             (s[i]>='0'&&s[i]<='9')||s[i]=='_'||s[i]=='-')) return false;
    return true;
}
bool printable(const char* s) {
    for(;*s;++s) if(*s<32 || *s>126) return false;
    return true;
}
// Challenge grammar is deliberately small: flat object, no escapes, unique keys,
// unsigned decimal integers, ASCII strings. ArduinoJson alone permits duplicate keys.
struct Json {
    const char* p; const char* end;
    void ws() { while(p<end && (*p==' '||*p=='\t'||*p=='\r'||*p=='\n')) ++p; }
    bool token(char ch) { ws(); if(p==end||*p!=ch) return false; ++p; return true; }
    bool string(char* out,size_t cap) {
        if(!token('"')) return false;
        size_t n=0;
        while(p<end && *p!='"') {
            if(*p<32 || *p>126 || *p=='\\' || n+1>=cap) return false;
            out[n++]=*p++;
        }
        out[n]=0; if(p==end) return false; ++p; return true;
    }
    bool number(uint64_t& value) {
        ws(); value=0;
        if(p==end||*p<'0'||*p>'9') return false;
        if(*p=='0' && p+1<end && p[1]>='0'&&p[1]<='9') return false;
        while(p<end && *p>='0'&&*p<='9') {
            value=value*10+unsigned(*p++-'0');
            if(value>9007199254740991ULL) return false;
        }
        return true;
    }
};
}
bool validConfiguration(const char* ssid,const char* password,const char* id,const char* secret) {
    if(!ssid || !password || !id || !secret) return false;
    for(const char* p=secret;*p;++p) if(*p<33 || *p>126) return false;
    return strlen(ssid)>=1 && strlen(ssid)<=32 && strcmp(ssid,"CHANGE_ME") &&
        strlen(password)>=8 && strlen(password)<=63 && strcmp(password,"CHANGE_ME") &&
        deviceId(id) && strlen(secret)>=32 && strlen(secret)<=128 && printable(secret) &&
        !strstr(secret,"CHANGE_ME");
}
namespace Protocol {
bool hexId(const char* s,size_t length) {
    if(strlen(s)!=length) return false;
    for(size_t i=0;i<length;++i) if(!((s[i]>='0'&&s[i]<='9')||(s[i]>='a'&&s[i]<='f'))) return false;
    return true;
}
bool canonical(const Packet& p,char* out,size_t capacity) {
    if(!deviceId(p.deviceId)||!hexId(p.bootId,32)||!p.sequence||p.uptimeMs>9007199254740991ULL) return false;
    const bool hello=!strcmp(p.type,"hello"), challengeType=!strcmp(p.type,"challenge");
    const bool gps=!strcmp(p.type,"gps"),health=!strcmp(p.type,"health");
    if(!hello&&!challengeType&&!gps&&!health) return false;
    if(hello ? p.sessionId[0]!=0 : !hexId(p.sessionId,32)) return false;
    char payload[Config::maxNmea+1]={};
    if(gps) {
        size_t n=strlen(p.nmea); if(n<9||n>Config::maxNmea||!printable(p.nmea)) return false;
        memcpy(payload,p.nmea,n+1);
    }
    if(health) {
        if((p.gpsFix&&!p.gpsConnected)||p.wifiRssi>0||p.wifiRssi<-127) return false;
        snprintf(payload,sizeof(payload),"%d,%d,%d",p.gpsConnected?1:0,p.gpsFix?1:0,p.wifiRssi);
    }
    const int n=snprintf(out,capacity,"GPSUDP1\n%s\n%s\n%s\n%s\n%lu\n%llu\n%s",
        p.type,p.deviceId,p.bootId,p.sessionId,(unsigned long)p.sequence,
        (unsigned long long)p.uptimeMs,payload);
    return n>0 && size_t(n)<capacity;
}
bool sign(const Packet& p,const char* secret,char signature[65]) {
    char bytes[384]; unsigned char digest[32];
    if(!canonical(p,bytes,sizeof(bytes))) return false;
    const auto* info=mbedtls_md_info_from_type(MBEDTLS_MD_SHA256);
    if(!info || mbedtls_md_hmac(info,reinterpret_cast<const unsigned char*>(secret),strlen(secret),
            reinterpret_cast<const unsigned char*>(bytes),strlen(bytes),digest)!=0) return false;
    static const char hex[]="0123456789abcdef";
    for(unsigned i=0;i<32;++i) { signature[i*2]=hex[digest[i]>>4]; signature[i*2+1]=hex[digest[i]&15]; }
    signature[64]=0; return true;
}
bool encode(const Packet& p,const char* secret,char* out,size_t capacity) {
    char signature[65]; if(!sign(p,secret,signature)) return false;
    StaticJsonDocument<768> doc;
    doc["version"]=1; doc["type"]=p.type; doc["deviceId"]=p.deviceId;
    doc["bootId"]=p.bootId; doc["sessionId"]=p.sessionId;
    doc["sequence"]=p.sequence; doc["uptimeMs"]=p.uptimeMs;
    if(!strcmp(p.type,"gps")) doc["nmea"]=p.nmea;
    if(!strcmp(p.type,"health")) {
        doc["gpsConnected"]=p.gpsConnected; doc["gpsFix"]=p.gpsFix; doc["wifiRssi"]=p.wifiRssi;
    }
    doc["signature"]=signature;
    size_t n=measureJson(doc);
    if(doc.overflowed()||n>Config::maxPacket||n>=capacity) return false;
    return serializeJson(doc,out,capacity)==n;
}
bool challenge(const char* data,size_t length,const char* secret,Challenge& out) {
    if(!length||length>Config::maxPacket) return false;
    Json json{data,data+length}; if(!json.token('{')) return false;
    unsigned mask=0;
    Challenge value;
    for(unsigned count=0;count<8;++count) {
        char key[20]; if(!json.string(key,sizeof(key))||!json.token(':')) return false;
        const char* keys[]={"version","type","deviceId","bootId","sessionId","sequence","uptimeMs","signature"};
        unsigned index=0; while(index<8&&strcmp(key,keys[index])) ++index;
        if(index==8||(mask&(1u<<index))) return false;
        mask|=1u<<index;
        uint64_t number=0; char type[16];
        switch(index) {
            case 0: if(!json.number(number)||number!=1) return false; break;
            case 1: if(!json.string(type,sizeof(type))||strcmp(type,"challenge")) return false; break;
            case 2: if(!json.string(value.deviceId,sizeof(value.deviceId))||!deviceId(value.deviceId)) return false; break;
            case 3: if(!json.string(value.bootId,sizeof(value.bootId))||!hexId(value.bootId,32)) return false; break;
            case 4: if(!json.string(value.sessionId,sizeof(value.sessionId))||!hexId(value.sessionId,32)) return false; break;
            case 5: if(!json.number(number)||!number||number>UINT32_MAX) return false; value.sequence=uint32_t(number); break;
            case 6: if(!json.number(value.uptimeMs)) return false; break;
            case 7: if(!json.string(value.signature,sizeof(value.signature))||!hexId(value.signature,64)) return false; break;
        }
        if(count<7&&!json.token(',')) return false;
    }
    if(mask!=255||!json.token('}')) return false;
    json.ws(); if(json.p!=json.end) return false;
    Packet p("challenge",value.deviceId,value.bootId,value.sessionId,value.sequence,value.uptimeMs);
    char expected[65]; if(!sign(p,secret,expected)) return false;
    unsigned difference=0; for(unsigned i=0;i<64;++i) difference|=unsigned(expected[i]^value.signature[i]);
    if(difference) return false;
    out=value; return true;
}
}
void Session::reset(const char* boot) {
    strncpy(boot_,boot,sizeof(boot_)-1); boot_[32]=0; disconnect();
}
void Session::disconnect() { session_[0]=0; pending_=false; acceptedAt_=helloAt_=0; }
bool Session::helloDue(uint32_t now) const {
    if(pending_) return uint32_t(now-helloAt_)>=Config::helloMs;
    return !ready()||uint32_t(now-acceptedAt_)>=Config::renewalMs;
}
void Session::sentHello(uint32_t sequence,uint64_t uptime,uint32_t now) {
    pending_=true; helloSequence_=sequence; helloUptime_=uptime; helloAt_=now;
}
bool Session::accept(const char* session,uint32_t sequence,uint64_t uptime,uint32_t now) {
    if(!pending_||sequence!=helloSequence_||uptime!=helloUptime_||
       uint32_t(now-helloAt_)>=Config::challengeMs||!Protocol::hexId(session,32)) return false;
    memcpy(session_,session,33); pending_=false; acceptedAt_=now; return true;
}

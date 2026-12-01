#include "GpsReader.h"
#include <cstring>
#include <cstdlib>

namespace {
int hex(char ch) {
    if(ch >= '0' && ch <= '9') return ch-'0';
    if(ch >= 'A' && ch <= 'F') return ch-'A'+10;
    if(ch >= 'a' && ch <= 'f') return ch-'a'+10;
    return -1;
}
bool field(const char* line, unsigned index, char* out, size_t cap) {
    const char* p=line;
    for(unsigned i=0; i<index; ++i) {
        p=strchr(p,','); if(!p) return false; ++p;
    }
    size_t n=strcspn(p,",*");
    if(n>=cap) return false;
    memcpy(out,p,n); out[n]=0; return true;
}
bool epoch(const char* value) {
    size_t n=strlen(value);
    if(n<6 || n>13) return false;
    if(n>6 && (value[6]!='.' || n==7)) return false;
    for(size_t i=0;i<n;++i) {
        if(i==6 && value[i]=='.') continue;
        if(value[i]<'0'||value[i]>'9') return false;
    }
    return (value[0]-'0')*10+value[1]-'0'<24 &&
        (value[2]-'0')*10+value[3]-'0'<60 && (value[4]-'0')*10+value[5]-'0'<60;
}
}
void GpsReader::tick(uint32_t now) {
    if(collecting_ && uint32_t(now-lastByte_)>=1000) {
        collecting_=false; length_=0; cr_=false; ++rejected;
        ggaValid_=rmcValid_=false;
    }
}
bool GpsReader::connected(uint32_t now) const {
    return seen_ && uint32_t(now-lastSentence_)<Config::gpsTimeoutMs;
}
bool GpsReader::hasFix(uint32_t now) const {
    return connected(now) && ggaValid_ && rmcValid_ &&
        paired_ && uint32_t(now-pairedAt_)<Config::gpsTimeoutMs;
}
bool GpsReader::feed(char ch,uint32_t now) {
    tick(now); lastByte_=now;
    if(ch=='$') { collecting_=true; cr_=false; length_=0; line_[length_++]=ch; return false; }
    if(!collecting_) return false;
    if(ch=='\n') {
        collecting_=false; line_[length_]=0;
        const int result=validate(now);
        if(result==1) return true;
        if(result==2) return false;
        ++rejected; ggaValid_=rmcValid_=false; return false;
    }
    if(ch=='\r' && !cr_) { cr_=true; return false; }
    if(cr_ || ch<32 || ch>126 || length_>=Config::maxNmea) {
        collecting_=false; length_=0; ++rejected; ggaValid_=rmcValid_=false; return false;
    }
    line_[length_++]=ch; return false;
}
int GpsReader::validate(uint32_t now) {
    if(length_<9 || line_[0]!='$' || line_[6]!=',') return 0;
    const char* star=strchr(line_,'*');
    if(!star || star!=line_+length_-3 || hex(star[1])<0 || hex(star[2])<0) return false;
    unsigned sum=0; for(const char* p=line_+1;p<star;++p) sum^=unsigned(*p);
    if(sum!=unsigned(hex(star[1])*16+hex(star[2]))) return false;
    if(line_[1]!='G' || (line_[2]!='P' && line_[2]!='N') ||
       (strncmp(line_+3,"GGA",3) && strncmp(line_+3,"RMC",3) &&
        strncmp(line_+3,"GSA",3) && strncmp(line_+3,"GSV",3))) return 2;
    unsigned commas=0; for(const char* p=line_;p<star;++p) if(*p==',')++commas;
    if((!strncmp(line_+3,"GGA",3)&&commas<14)||(!strncmp(line_+3,"RMC",3)&&commas<11)||
       (!strncmp(line_+3,"GSA",3)&&commas<17)||(!strncmp(line_+3,"GSV",3)&&commas<3))return false;
    seen_=true; lastSentence_=now;
    char time[16]={}, status[8]={};
    if(!strncmp(line_+3,"GGA",3)) {
        ggaAt_=now;
        ggaValid_=field(line_,1,time,sizeof(time)) && epoch(time) &&
            field(line_,6,status,sizeof(status)) && status[0]>='1' && status[0]<='8' && !status[1];
        strncpy(ggaEpoch_,time,sizeof(ggaEpoch_)-1);
    } else if(!strncmp(line_+3,"RMC",3)) {
        rmcAt_=now;
        rmcValid_=field(line_,1,time,sizeof(time)) && epoch(time) &&
            field(line_,2,status,sizeof(status)) && !strcmp(status,"A");
        strncpy(rmcEpoch_,time,sizeof(rmcEpoch_)-1);
    }
    // A health tick between GGA and RMC must not call a fresh prior pair "no fix".
    if(ggaValid_ && rmcValid_ && strcmp(ggaEpoch_,rmcEpoch_)==0 &&
       uint32_t(now-ggaAt_)<Config::gpsTimeoutMs && uint32_t(now-rmcAt_)<Config::gpsTimeoutMs) {
        const uint32_t ggaAge=now-ggaAt_,rmcAge=now-rmcAt_;
        paired_=true; pairedAt_=now-(ggaAge>rmcAge?ggaAge:rmcAge);
    }
    return true;
}

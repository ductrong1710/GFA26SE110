#pragma once
#include "GpsReader.h"
struct DeviceHealth {
    bool gpsConnected = false, gpsFix = false;
    uint32_t transmissions = 0, errors = 0;
    void received(const GpsReader& gps,uint32_t now);
};
class RetrySchedule {
public:
    bool due(uint32_t now) const { return !attempted_ || uint32_t(now-last_)>=delay_; }
    void attempt(uint32_t now) {
        last_=now; attempted_=true; delay_=delay_ ? (delay_<16000 ? delay_*2 : 30000) : 2000;
    }
    void connected() { attempted_=false; delay_=0; }
private:
    bool attempted_=false;
    uint32_t last_=0,delay_=0;
};

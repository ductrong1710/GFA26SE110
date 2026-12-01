#pragma once
#include "DeviceHealth.h"
class WiFiManager {
public:
    void begin(const char* ssid,const char* password);
    void update(uint32_t now);
    bool connected() const;
    uint32_t reconnections() const { return reconnects_; }
private:
    const char* ssid_=nullptr; const char* password_=nullptr;
    RetrySchedule retry_;
    bool wasConnected_=false;
    uint32_t reconnects_=0;
};

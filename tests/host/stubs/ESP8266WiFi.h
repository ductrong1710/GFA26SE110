#pragma once
#include "Arduino.h"
constexpr int WL_CONNECTED = 3;
constexpr int WIFI_OFF = 0, WIFI_STA = 1, WIFI_AP = 2, WIFI_NONE_SLEEP = 0;
struct IPAddress {
    uint8_t bytes[4]{};
    IPAddress() = default;
    IPAddress(uint8_t a,uint8_t b,uint8_t c,uint8_t d):bytes{a,b,c,d} {}
    bool operator==(const IPAddress& other) const { return std::equal(bytes,bytes+4,other.bytes); }
    bool operator!=(const IPAddress& other) const { return !(*this==other); }
    String toString() const { return std::to_string(bytes[0])+"."+std::to_string(bytes[1])+"."+std::to_string(bytes[2])+"."+std::to_string(bytes[3]); }
};
struct WiFiStub {
    int connection = WL_CONNECTED, currentMode = WIFI_STA, attempts = 0;
    bool apEnabled = false, apSucceeds = true, persistenceEnabled = true;
    String apSsid, apPassword, stationSsid, stationPassword;
    IPAddress apAddress{192,168,4,1}, stationAddress{192,168,1,9};
    int status() { return connection; } int RSSI() { return -60; }
    void persistent(bool enabled) { persistenceEnabled=enabled; } void setAutoReconnect(bool) {} void setSleepMode(int) {}
    bool mode(int value) { currentMode=value; return true; }
    void disconnect() { connection=0; }
    void begin(const char* ssid,const char* password) { ++attempts; stationSsid=ssid; stationPassword=password; }
    bool softAPConfig(IPAddress ip,IPAddress,IPAddress) { apAddress=ip; return true; }
    bool softAP(const char* ssid,const char* password=nullptr,int=1) { apSsid=ssid; apPassword=password?password:""; apEnabled=apSucceeds; return apSucceeds; }
    bool softAPdisconnect(bool) { apEnabled=false; return true; }
    IPAddress softAPIP() { return apAddress; } IPAddress localIP() { return stationAddress; }
};
struct EspStub {
    unsigned freeHeap = 40000;
    unsigned maxFreeBlock = 40000;
    unsigned getFreeHeap() { return freeHeap; }
    unsigned getMaxFreeBlockSize() { return maxFreeBlock; }
    unsigned getChipId() { return 0xabc123; }
};
extern WiFiStub WiFi;
extern EspStub ESP;

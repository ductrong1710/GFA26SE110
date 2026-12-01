#pragma once
#include "Protocol.h"
#include "DeviceHealth.h"
#include <WiFiUdp.h>
class GpsTransmitter {
public:
    bool begin(const char* deviceId,const char* secret);
    void update(bool connected,uint32_t now,uint64_t uptime,DeviceHealth& health,int rssi);
    void sendGps(const char* sentence,uint32_t now,uint64_t uptime,DeviceHealth& health);
private:
    void newBoot();
    bool send(Protocol::Packet& packet,DeviceHealth& health);
    uint32_t nextSequence();
    WiFiUDP udp_;
    IPAddress destination_;
    const char* device_=nullptr; const char* secret_=nullptr;
    Session session_;
    uint32_t sequence_=0,lastHealth_=0;
    bool socketOpen_=false,healthDue_=false;
};

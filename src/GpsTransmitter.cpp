#include "GpsTransmitter.h"
#include <esp_system.h>
#include <cstring>
bool GpsTransmitter::begin(const char* id,const char* secret) {
    device_=id; secret_=secret;
    if(!destination_.fromString(GPS_PI_IP)) return false;
    // No DNS, broadcast, multicast, public Internet or Tello network destinations.
    const bool privateIp=destination_[0]==10 ||
        (destination_[0]==172&&destination_[1]>=16&&destination_[1]<=31) ||
        (destination_[0]==192&&destination_[1]==168);
    if(!privateIp || destination_[3]==0 || destination_[3]==255 ||
       (destination_[0]==192&&destination_[1]==168&&destination_[2]==10)) return false;
    return true;
}
void GpsTransmitter::newBoot() {
    unsigned char random[16]; esp_fill_random(random,sizeof(random));
    char boot[33]; static const char hex[]="0123456789abcdef";
    for(unsigned i=0;i<16;++i) { boot[i*2]=hex[random[i]>>4]; boot[i*2+1]=hex[random[i]&15]; }
    boot[32]=0; session_.reset(boot); sequence_=0;
}
uint32_t GpsTransmitter::nextSequence() { return ++sequence_; }
bool GpsTransmitter::send(Protocol::Packet& packet,DeviceHealth& health) {
    char bytes[Config::maxPacket+1];
    if(!Protocol::encode(packet,secret_,bytes,sizeof(bytes)) ||
       !udp_.beginPacket(destination_,GPS_UDP_PORT) ||
       udp_.write(reinterpret_cast<const uint8_t*>(bytes),strlen(bytes))!=strlen(bytes) ||
       udp_.endPacket()!=1) { ++health.errors; return false; }
    ++health.transmissions; return true;
}
void GpsTransmitter::update(bool connected,uint32_t now,uint64_t uptime,DeviceHealth& health,int rssi) {
    if(!connected) {
        if(socketOpen_) udp_.stop();
        socketOpen_=false; session_.disconnect(); return;
    }
    if(!socketOpen_) {
        if(!udp_.begin(0)) { ++health.errors; return; }
        socketOpen_=true;
        if(!session_.boot()[0]) newBoot(); // Wi-Fi entropy is available before generating the boot nonce.
    }
    if(sequence_>=UINT32_MAX-100) newBoot();
    // Bounded receive work keeps hostile traffic from starving UART draining.
    for(unsigned i=0;i<4;++i) {
        const int n=udp_.parsePacket(); if(n<=0) break;
        if(n>int(Config::maxPacket)||udp_.remoteIP()!=destination_||udp_.remotePort()!=GPS_UDP_PORT) {
            udp_.flush(); continue;
        }
        char bytes[Config::maxPacket+1];
        const int received=udp_.read(reinterpret_cast<uint8_t*>(bytes),sizeof(bytes)-1);
        Protocol::Challenge c;
        if(received!=n||!Protocol::challenge(bytes,size_t(received),secret_,c) ||
           strcmp(c.deviceId,device_)||strcmp(c.bootId,session_.boot())||
           !session_.accept(c.sessionId,c.sequence,c.uptimeMs,now)) { ++health.errors; continue; }
        healthDue_=true;
    }
    if(session_.helloDue(now)) {
        Protocol::Packet hello("hello",device_,session_.boot(),"",nextSequence(),uptime);
        if(send(hello,health)) session_.sentHello(hello.sequence,uptime,now);
    }
    if(session_.ready()&&(healthDue_||uint32_t(now-lastHealth_)>=Config::heartbeatMs)) {
        Protocol::Packet packet("health",device_,session_.boot(),session_.id(),nextSequence(),uptime);
        packet.gpsConnected=health.gpsConnected; packet.gpsFix=health.gpsFix;
        packet.wifiRssi=rssi>0?0:(rssi<-127?-127:rssi);
        send(packet,health); lastHealth_=now; healthDue_=false;
    }
}
void GpsTransmitter::sendGps(const char* sentence,uint32_t,uint64_t uptime,DeviceHealth& health) {
    if(!socketOpen_||!session_.ready()||sequence_>=UINT32_MAX-100) return;
    Protocol::Packet packet("gps",device_,session_.boot(),session_.id(),nextSequence(),uptime);
    packet.nmea=sentence; send(packet,health);
}

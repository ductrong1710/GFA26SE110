#include "GpsTransmitter.h"
#include "WiFiManager.h"
#include <WiFi.h>
#include <ArduinoJson.h>
#include <cassert>
#include <cstring>
#include <cstdio>
std::vector<std::string> WiFiUDP::sent;
std::deque<Incoming> WiFiUDP::incoming;
bool WiFiUDP::failSend=false;
SerialStub Serial;WiFiStub WiFi;
const char* key="test-only-gps-key-0123456789abcdef";
void replyToHello(const std::string& text,bool valid=true) {
    StaticJsonDocument<768> hello;assert(!deserializeJson(hello,text));
    Protocol::Packet p("challenge",hello["deviceId"],hello["bootId"],"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",hello["sequence"],hello["uptimeMs"]);
    char data[769];assert(Protocol::encode(p,valid?key:"wrong-secret",data,sizeof(data)));
    IPAddress pi;assert(pi.fromString(GPS_PI_IP));WiFiUDP::incoming.push_back({data,pi,GPS_UDP_PORT});
}
int main(){
    GpsTransmitter tx; DeviceHealth health;health.gpsConnected=true;health.gpsFix=true;
    assert(tx.begin("UAV-GPS-01",key));
    tx.update(false,0,0,health,-60);tx.sendGps("$GPGSV,1,1,00*79",0,0,health);assert(WiFiUDP::sent.empty());
    tx.update(true,10,10,health,-60);assert(WiFiUDP::sent.size()==1);
    const auto hello=WiFiUDP::sent.back();replyToHello(hello,false);
    tx.update(true,20,20,health,-60);assert(health.errors==1);assert(WiFiUDP::sent.size()==1);
    replyToHello(hello);tx.update(true,30,30,health,-60);assert(WiFiUDP::sent.size()==2);
    tx.sendGps("$GPGSV,1,1,00*79",31,31,health);assert(WiFiUDP::sent.size()==3);
    tx.update(false,40,40,health,-60);tx.sendGps("$GPGSV,1,1,00*79",41,41,health);
    assert(WiFiUDP::sent.size()==3);
    tx.update(true,50,50,health,-60);assert(WiFiUDP::sent.size()==4);
    replyToHello(hello);tx.update(true,60,60,health,-60);assert(WiFiUDP::sent.size()==4);
    replyToHello(WiFiUDP::sent.back());tx.update(true,70,70,health,-60);
    assert(WiFiUDP::sent.size()==5); // Only health: no offline GPS was retained/replayed.
    health.gpsConnected=false;health.gpsFix=false;
    tx.update(true,3070,3070,health,-80);
    StaticJsonDocument<768> status;assert(!deserializeJson(status,WiFiUDP::sent.back()));
    assert(status["type"]=="health" && status["gpsConnected"]==false && status["gpsFix"]==false);
    WiFiManager manager;manager.begin("ap","password");assert(!WiFi.persistentValue);
    manager.update(0);assert(WiFi.begins==1);manager.update(1999);assert(WiFi.begins==1);
    manager.update(2000);assert(WiFi.begins==2);WiFi.state=WL_CONNECTED;manager.update(2001);
    WiFi.state=0;manager.update(2002);assert(WiFi.begins==3);
    puts("transmitter authentication/reconnect/no-queue and Wi-Fi backoff checks passed");
}

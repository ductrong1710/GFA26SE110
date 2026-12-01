#pragma once
#include "WiFiUdp.h"
#define WL_CONNECTED 3
#define WIFI_STA 1
struct SerialStub {template<class... T> void printf(const char*,T...){} void println(const char*){}};
extern SerialStub Serial;
struct WiFiStub {
    int state=0,begins=0;bool persistentValue=true;
    void persistent(bool value){persistentValue=value;}
    void mode(int){}void setAutoReconnect(bool){}void setSleep(bool){}
    int status()const{return state;}
    int RSSI()const{return -62;}
    IPAddress localIP()const{return IPAddress();}
    void disconnect(bool,bool){state=0;}
    void begin(const char*,const char*){++begins;}
};
extern WiFiStub WiFi;

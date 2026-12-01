#include "WiFiManager.h"
#include <WiFi.h>
void WiFiManager::begin(const char* ssid,const char* password) {
    ssid_=ssid; password_=password;
    WiFi.persistent(false); WiFi.mode(WIFI_STA);
    WiFi.setAutoReconnect(false); WiFi.setSleep(false);
}
bool WiFiManager::connected() const { return WiFi.status()==WL_CONNECTED; }
void WiFiManager::update(uint32_t now) {
    if(!ssid_) return;
    if(connected()) {
        if(!wasConnected_) Serial.printf("[WIFI] connected ip=%s rssi=%d\n",WiFi.localIP().toString().c_str(),WiFi.RSSI());
        wasConnected_=true; retry_.connected(); return;
    }
    if(wasConnected_) Serial.println("[WIFI] disconnected");
    wasConnected_=false;
    if(retry_.due(now)) {
        WiFi.disconnect(false,false);
        WiFi.begin(ssid_,password_);
        retry_.attempt(now); ++reconnects_;
    }
}

#include <Arduino.h>
#include <WiFi.h>
#include <esp_timer.h>
#include "Config.h"
#include "GpsReader.h"
#include "GpsTransmitter.h"
#include "WiFiManager.h"
#include "DeviceHealth.h"
#if __has_include("Secrets.h")
#include "Secrets.h"
#else
#include "Secrets.example.h"
#endif
namespace {
HardwareSerial gpsUart(2);
GpsReader gps;
GpsTransmitter transmitter;
WiFiManager wifi;
DeviceHealth health;
bool configured=false;
uint32_t loggedAt=0;
uint64_t uptime() { return uint64_t(esp_timer_get_time())/1000; }
}
void setup() {
    Serial.begin(115200);
    gpsUart.setRxBufferSize(1024);
    gpsUart.begin(GPS_UART_BAUD,SERIAL_8N1,GPS_UART_RX,GPS_UART_TX);
    configured=validConfiguration(Secrets::wifiSsid,Secrets::wifiPassword,Secrets::deviceId,Secrets::sharedSecret);
    if(configured) configured=transmitter.begin(Secrets::deviceId,Secrets::sharedSecret);
    Serial.printf("[GPS] device=%s uart=%u RX=%d TX=%d configured=%d\n",
        Secrets::deviceId,unsigned(GPS_UART_BAUD),GPS_UART_RX,GPS_UART_TX,configured);
    if(configured) wifi.begin(Secrets::wifiSsid,Secrets::wifiPassword);
    else Serial.println("[CONFIG] Set valid Secrets.h and private Pi address; networking disabled");
}
void loop() {
    const uint32_t now=millis();
    gps.tick(now);
    health.received(gps,now);
    if(configured) {
        wifi.update(now);
        transmitter.update(wifi.connected(),now,uptime(),health,WiFi.RSSI());
    }
    // Never retain a send queue. A sentence read offline is discarded after diagnostics.
    for(unsigned count=0;count<512 && gpsUart.available();++count) {
        if(gps.feed(char(gpsUart.read()),millis())) {
            health.received(gps,millis());
            if(configured && wifi.connected()) transmitter.sendGps(gps.sentence(),millis(),uptime(),health);
        }
    }
    if(uint32_t(now-loggedAt)>=3000) {
        health.received(gps,now);
        Serial.printf("[HEALTH] device=%s wifi=%d ip=%s rssi=%d gpsUart=%d fix=%d tx=%lu errors=%lu reconnects=%lu rejectedNmea=%lu\n",
            Secrets::deviceId,wifi.connected(),WiFi.localIP().toString().c_str(),WiFi.RSSI(),
            health.gpsConnected,health.gpsFix,(unsigned long)health.transmissions,
            (unsigned long)health.errors,(unsigned long)wifi.reconnections(),(unsigned long)gps.rejected);
        loggedAt=now;
    }
    yield();
}

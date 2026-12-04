#pragma once
constexpr int WL_CONNECTED = 3;
struct WiFiStub { int status() { return WL_CONNECTED; } int RSSI() { return -60; } };
struct EspStub { unsigned getFreeHeap() { return 30000; } };
extern WiFiStub WiFi;
extern EspStub ESP;

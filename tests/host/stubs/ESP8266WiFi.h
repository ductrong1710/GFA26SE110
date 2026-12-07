#pragma once
constexpr int WL_CONNECTED = 3;
struct WiFiStub { int status() { return WL_CONNECTED; } int RSSI() { return -60; } };
struct EspStub { unsigned freeHeap = 40000; unsigned getFreeHeap() { return freeHeap; } };
extern WiFiStub WiFi;
extern EspStub ESP;

#include <cassert>
#include <cstdio>
#include "Config.h"
#include "settings/RuntimeSettings.h"
#include "network/WiFiManager.h"

namespace {
void stationOnly() {
    assert(WiFi.currentMode == WIFI_STA && !WiFi.apEnabled);
    assert(!WiFi.persistenceEnabled);
}
void unavailableGateway(int failureStatus, uint32_t started) {
    WiFi = WiFiStub{};
    HardwareStub::now = started;
    DeviceSettingsData settings;
    settings.gatewaySsid = "FIELD-GATEWAY";
    settings.gatewayPassword = "incorrect-password";
    RuntimeSettings::activate(settings);
    WiFiManager manager;
    manager.begin(); stationOnly();
    manager.update();
    assert(WiFi.attempts == 1 && !manager.connected());
    assert(WiFi.stationSsid == "FIELD-GATEWAY" && WiFi.stationPassword == "incorrect-password");
    WiFi.connection = failureStatus; // SDK no-SSID / connect-failed outcomes.
    HardwareStub::now = uint32_t(started + Config::WIFI_CONNECT_TIMEOUT_MS - 1);
    manager.update(); assert(WiFi.attempts == 1 && WiFi.connection == failureStatus); stationOnly();
    HardwareStub::now = uint32_t(started + Config::WIFI_CONNECT_TIMEOUT_MS);
    manager.update(); assert(WiFi.attempts == 1 && WiFi.connection == 0); stationOnly();
    HardwareStub::now = uint32_t(started + Config::WIFI_RECONNECT_INTERVAL_MS - 1);
    manager.update(); assert(WiFi.attempts == 1);
    HardwareStub::now = uint32_t(started + Config::WIFI_RECONNECT_INTERVAL_MS);
    manager.update(); assert(WiFi.attempts == 2); stationOnly();
    // Gateway appears: one connection generation, then stable updates do not retry.
    WiFi.connection = WL_CONNECTED;
    manager.update(); assert(manager.connected() && manager.generation() == 1);
    manager.update(); assert(WiFi.attempts == 2 && manager.generation() == 1);
    // Loss of a working connection retries STA immediately, never opens setup Wi-Fi.
    WiFi.connection = 0;
    manager.update(); assert(WiFi.attempts == 3 && !manager.connected()); stationOnly();
    WiFi.connection = WL_CONNECTED;
    manager.update(); assert(manager.generation() == 2);
    // A controlled restart of association uses newly activated credentials.
    settings.gatewaySsid = "REPLACEMENT-GATEWAY";
    settings.gatewayPassword = "replacement-password";
    RuntimeSettings::activate(settings);
    manager.begin(); manager.update();
    assert(WiFi.attempts == 4);
    assert(WiFi.stationSsid == "REPLACEMENT-GATEWAY" && WiFi.stationPassword == "replacement-password");
    stationOnly();
}
}
int main() {
    unavailableGateway(1, 1000); // WL_NO_SSID_AVAIL
    unavailableGateway(4, UINT32_MAX - 5000); // WL_CONNECT_FAILED across millis wrap
    WiFi = WiFiStub{};
    RuntimeSettings::activate(DeviceSettingsData{});
    WiFiManager unconfigured; unconfigured.begin(); unconfigured.update();
    assert(WiFi.attempts == 0); stationOnly();
    puts("wifi_runtime_test: runtime credentials, unavailable gateway timeout/retry, reconnect, millis wrap and STA-only operation passed");
}

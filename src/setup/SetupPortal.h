#pragma once
#include <ESP8266WebServer.h>
#include <Arduino.h>
#include <ArduinoJson.h>
#include "settings/DeviceSettings.h"

// Owns port 80 only while normal node networking is stopped by NodeApp.
class SetupPortal {
public:
    explicit SetupPortal(DeviceSettings& settings) : settings_(settings) {}
    bool begin();
    static bool parseBody(const String& raw, JsonDocument& doc);
    static bool readFields(JsonDocument& doc, DeviceSettingsData& value);
    void loop();
    void stop();
    bool active() const { return active_; }
    bool saved() const { return saved_; }
    static constexpr uint32_t LIFETIME_MS = 10UL * 60UL * 1000UL;
private:
    DeviceSettings& settings_;
    ESP8266WebServer server_{80};
    bool active_ = false, saved_ = false, routesReady_ = false;
    uint32_t openedAt_ = 0, nextAttemptAt_ = 0;
    std::string token_;
    bool allowed();
    void headers();
    void error(int status, const char* code);
    void read();
    void save(bool preview = false);
};

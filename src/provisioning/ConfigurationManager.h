#pragma once
#include "storage/RecordStore.h"
#include "drivers/DriverRegistry.h"
#include <ArduinoJson.h>
#include <string>

struct ProvisioningResult {
    int id = 0, version = 0;
    std::string hash, status = "NONE", error;
};

class ConfigurationManager {
public:
    ConfigurationManager(RecordStore& store, DriverRegistry& drivers) : store_(store), drivers_(drivers) {}
    bool begin();
    ProvisioningResult apply(const std::string& envelope);
    ProvisioningResult current() const { return current_; }
    bool ready() const { return ready_; }
    bool dynamic() const { return settings_.dynamic; }
    uint32_t interval() const { return settings_.interval; }
    bool sample(Measurement& record);
    static bool decode(const std::string& envelope, JsonDocument& doc);
    static std::string requestMessage(JsonVariantConst body, const std::string& nonce);
private:
    struct Settings {
        struct Binding {
            size_t driverIndex = 0;
            const char* measurementCode = nullptr;
            char serial[65]{}, channel[65]{};
        } bindings[MAX_MEASUREMENTS];
        size_t bindingCount = 0;
        bool dynamic = false;
        bool dht = Config::DHT_ENABLED, soil = Config::SOIL_ENABLED;
        uint8_t pin = Config::DHT_PIN;
        int dry = Config::SOIL_DRY_ADC, wet = Config::SOIL_WET_ADC;
        int low = Config::SOIL_DISCONNECTED_LOW, high = Config::SOIL_DISCONNECTED_HIGH;
        uint32_t interval = Config::SENSOR_READ_INTERVAL_MS;
    } settings_;
    RecordStore& store_;
    DriverRegistry& drivers_;
    ProvisioningResult current_;
    bool ready_ = false;
    bool initialize(const Settings& config);
    const char* validate(JsonVariantConst envelope, Settings& settings, bool restoring = false);
};

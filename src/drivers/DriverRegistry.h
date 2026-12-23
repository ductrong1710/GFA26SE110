#pragma once
#include "drivers/dht/Dht11Driver.h"
#include "drivers/soil/SoilMoistureDriver.h"

class DriverRegistry {
public:
    DriverRegistry() = default;
    DriverRegistry(const DriverRegistry&) = delete;
    DriverRegistry& operator=(const DriverRegistry&) = delete;
    size_t size() const { return sizeof(drivers_) / sizeof(drivers_[0]); }
    ISensorDriver* at(size_t index) { return index < size() ? drivers_[index] : nullptr; }
    const ISensorDriver* at(size_t index) const { return index < size() ? drivers_[index] : nullptr; }
    const ISensorDriver& reported(size_t index) const {
        const auto& primary = *at(index);
        if (&primary == &dht_ && secondDht_.configured() &&
            (!primary.configured() || secondDht_.health().errorCode)) return secondDht_;
        return primary;
    }
    ISensorDriver* find(const char* code);
    const ISensorDriver* find(const char* code) const;
    bool begin();
    bool configure(bool dhtEnabled, uint8_t pin, bool soilEnabled, int dry, int wet, int low, int high,
                   bool secondEnabled = false, uint8_t secondPin = Config::DHT_PIN) {
        secondDht_.configure(secondEnabled, secondPin);
        dht_.configure(dhtEnabled, pin); soil_.configure(soilEnabled, dry, wet, low, high);
        return begin();
    }
    // Manifest entries describe driver types, not individual wired sensors.
    size_t instanceCount() const { return size() + 1; }
    ISensorDriver* instance(size_t index) { return index == size() ? &secondDht_ : at(index); }
    SensorReading read();
private:
    Dht11Driver dht_, secondDht_{false};
    SoilMoistureDriver soil_;
    ISensorDriver* drivers_[2]{&dht_, &soil_};
};

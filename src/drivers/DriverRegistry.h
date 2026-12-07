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
    ISensorDriver* find(const char* code);
    const ISensorDriver* find(const char* code) const;
    bool begin();
    bool configure(bool dhtEnabled, uint8_t pin, bool soilEnabled, int dry, int wet, int low, int high) {
        dht_.configure(dhtEnabled, pin); soil_.configure(soilEnabled, dry, wet, low, high);
        return begin();
    }
    SensorReading read();
private:
    Dht11Driver dht_;
    SoilMoistureDriver soil_;
    ISensorDriver* drivers_[2]{&dht_, &soil_};
};

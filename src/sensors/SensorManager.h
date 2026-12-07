#pragma once
#include "drivers/DriverRegistry.h"
class SensorManager {
public:
    bool begin();
    SensorReading readSensors();
    void logDhtReading();
    void logSoilReading();
    const DriverRegistry& drivers() const { return drivers_; }
    DriverRegistry& drivers() { return drivers_; }
private:
    DriverRegistry drivers_;
};

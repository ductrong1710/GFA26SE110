#include "drivers/DriverRegistry.h"
#include <string.h>

const ISensorDriver* DriverRegistry::find(const char* code) const {
    if (!code) return nullptr;
    for (const auto driver : drivers_) {
        if (strcmp(code, driver->descriptor().driverCode) == 0) return driver;
    }
    return nullptr;
}
ISensorDriver* DriverRegistry::find(const char* code) {
    return const_cast<ISensorDriver*>(static_cast<const DriverRegistry&>(*this).find(code));
}
bool DriverRegistry::begin() {
    bool valid = secondDht_.begin();
    for (auto driver : drivers_) if (!driver->begin()) valid = false;
    return valid;
}
SensorReading DriverRegistry::read() {
    SensorReading reading;
    for (auto driver : drivers_) driver->read(reading);
    return reading;
}

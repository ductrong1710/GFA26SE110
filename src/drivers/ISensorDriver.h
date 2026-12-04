#pragma once
#include "drivers/DriverDescriptor.h"
#include "Models.h"

class ISensorDriver {
public:
    virtual ~ISensorDriver() = default;
    virtual const DriverDescriptor& descriptor() const = 0;
    virtual bool configured() const = 0;
    // Null means valid. Initialization must fail closed before touching pins.
    virtual const char* validateConfiguration() const = 0;
    virtual bool begin() = 0;
    virtual void read(SensorReading& reading) = 0;
    virtual void logReading() = 0;
    virtual DriverHealth health() const = 0;
};

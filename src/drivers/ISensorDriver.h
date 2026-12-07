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
    virtual void read(SensorSamples& samples) = 0;
    // Only the v1 adapter knows the historical fixed field names.
    void read(SensorReading& reading) {
        SensorSamples samples; read(samples);
        for (size_t i = 0; i < samples.count; ++i) {
            const auto& sample = samples.values[i];
            if (!strcmp(sample.measurementCode, "TEMPERATURE")) reading.temperature = sample.value;
            else if (!strcmp(sample.measurementCode, "HUMIDITY")) reading.humidity = sample.value;
            else if (!strcmp(sample.measurementCode, "SOIL_MOISTURE")) reading.soilMoisture = sample.value;
        }
    }
    virtual void logReading() = 0;
    virtual DriverHealth health() const = 0;
};

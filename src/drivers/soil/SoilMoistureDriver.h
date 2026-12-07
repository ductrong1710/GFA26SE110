#pragma once
#include "drivers/ISensorDriver.h"
#include "Config.h"

class SoilMoistureDriver final : public ISensorDriver {
public:
    explicit SoilMoistureDriver(bool enabled = Config::SOIL_ENABLED,
        int dry = Config::SOIL_DRY_ADC, int wet = Config::SOIL_WET_ADC,
        int low = Config::SOIL_DISCONNECTED_LOW, int high = Config::SOIL_DISCONNECTED_HIGH)
        : enabled_(enabled), dry_(dry), wet_(wet), low_(low), high_(high) {}
    const DriverDescriptor& descriptor() const override;
    bool configured() const override { return enabled_; }
    const char* validateConfiguration() const override;
    bool begin() override;
    void configure(bool enabled, int dry, int wet, int low, int high) {
        enabled_ = enabled; dry_ = dry; wet_ = wet; low_ = low; high_ = high;
    }
    using ISensorDriver::read;
    void read(SensorSamples& samples) override;
    void logReading() override;
    DriverHealth health() const override { return health_; }
private:
    bool enabled_;
    int dry_, wet_, low_, high_;
    int lastRaw_ = -1;
    bool initialized_ = false;
    DriverHealth health_{"NOT_INITIALIZED", nullptr};
};

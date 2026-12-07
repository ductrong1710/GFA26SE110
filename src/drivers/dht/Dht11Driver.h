#pragma once
#include "drivers/ISensorDriver.h"
#include "Config.h"
#if !DEMO_MODE
#include <DHT.h>
#endif

class Dht11Driver final : public ISensorDriver {
public:
    explicit Dht11Driver(bool enabled = Config::DHT_ENABLED, uint8_t pin = Config::DHT_PIN)
        : enabled_(enabled), pin_(pin)
#if !DEMO_MODE
        , dht_(pin, DHT11)
#endif
        {}
    const DriverDescriptor& descriptor() const override;
    bool configured() const override { return enabled_; }
    const char* validateConfiguration() const override;
    bool begin() override;
    void configure(bool enabled, uint8_t pin) {
        enabled_ = enabled; pin_ = pin;
#if !DEMO_MODE
        dht_ = DHT(pin, DHT11);
#endif
    }
    using ISensorDriver::read;
    void read(SensorSamples& samples) override;
    void logReading() override;
    DriverHealth health() const override { return health_; }
private:
    bool enabled_;
    uint8_t pin_;
    bool initialized_ = false;
    DriverHealth health_{"NOT_INITIALIZED", nullptr};
#if !DEMO_MODE
    DHT dht_;
#endif
};

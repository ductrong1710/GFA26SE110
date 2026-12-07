#include "drivers/dht/Dht11Driver.h"
#include "Logger.h"

namespace {
const MeasurementDefinition measurements[] = {
    {"TEMPERATURE", "temperature", "\xC2\xB0" "C"},
    {"HUMIDITY", "humidity", "%"}
};
const DriverDescriptor metadata{
    "DHT11", "DHT11", "1.0.0", "DIGITAL", "ESP8266", measurements, 2, "data",
    R"({"data":[4,5,12,13,14]})",
    R"({"type":"object","additionalProperties":false,"properties":{"enabled":{"type":"boolean","default":true},"pin":{"type":"integer","enum":[4,5,12,13,14],"default":4}},"required":["enabled","pin"]})"
};
}
const DriverDescriptor& Dht11Driver::descriptor() const { return metadata; }
const char* Dht11Driver::validateConfiguration() const {
    // Exclude flash, serial and boot-strap pins; D2/GPIO4 remains the default.
    return pin_ == 4 || pin_ == 5 || pin_ == 12 || pin_ == 13 || pin_ == 14 ? nullptr : "INVALID_PIN";
}
bool Dht11Driver::begin() {
    initialized_ = false;
    if (!enabled_) { health_ = {"DISABLED", nullptr}; return true; }
    if (const auto error = validateConfiguration()) {
        health_ = {"INVALID_CONFIGURATION", error}; return false;
    }
#if !DEMO_MODE
    dht_.begin();
#endif
    initialized_ = true;
    health_ = {DEMO_MODE ? "SIMULATED" : "READY", nullptr};
    return true;
}
void Dht11Driver::read(SensorSamples& samples) {
    float temperature = NAN, humidity = NAN;
    if (!enabled_ || !initialized_) {
        samples.add("TEMPERATURE", NAN); samples.add("HUMIDITY", NAN); return;
    }
#if DEMO_MODE
    temperature = random(250, 351) / 10.0f;
    humidity = random(500, 901) / 10.0f;
#else
    temperature = dht_.readTemperature();
    humidity = dht_.readHumidity();
    if (!isfinite(temperature) || temperature < -40 || temperature > 80) temperature = NAN;
    if (!isfinite(humidity) || humidity < 0 || humidity > 100) humidity = NAN;
#endif
    samples.add("TEMPERATURE", temperature); samples.add("HUMIDITY", humidity);
    const bool failed = isnan(temperature) || isnan(humidity);
    health_ = {failed ? "READ_ERROR" : DEMO_MODE ? "SIMULATED" : "READY", failed ? "READ_FAILED" : nullptr};
    if (failed) Logger::log("WARN", "DHT11 read failed; unavailable fields are null");
}
void Dht11Driver::logReading() {
#if DEMO_MODE
    Logger::log("DHT11", "DEMO_MODE enabled; physical sensor is not read");
#else
    if (!enabled_) { Logger::log("DHT11", "Sensor disabled"); return; }
    SensorReading reading; read(reading);
    if (!isfinite(reading.temperature) || !isfinite(reading.humidity)) {
        Logger::log("DHT11", "Read unavailable; check configuration, wiring and power"); return;
    }
    Serial.printf("[DHT11] Temperature: %.1f C | Humidity: %.1f %%\n", reading.temperature, reading.humidity);
#endif
}

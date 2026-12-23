#include "drivers/soil/SoilMoistureDriver.h"
#include "sensors/SensorMath.h"
#include "Logger.h"
#include <algorithm>
#include <array>

namespace {
const MeasurementDefinition measurements[] = {{"SOIL_MOISTURE", "soilMoisture", "%"}};
// The published 1.3.0 schema is immutable. Its suggested values are not runtime overrides.
const DriverDescriptor metadata{
    "SOIL_MOISTURE", "Soil moisture (analog)", "1.0.0", "ANALOG", "ESP8266", measurements, 1, "adc",
    R"({"adc":["A0"]})",
    R"({"type":"object","additionalProperties":false,"properties":{"enabled":{"type":"boolean","default":true},"pin":{"type":"string","enum":["A0"],"default":"A0"},"dryAdc":{"type":"integer","minimum":0,"maximum":1023,"default":800},"wetAdc":{"type":"integer","minimum":0,"maximum":1023,"default":350},"disconnectedLow":{"type":"integer","minimum":0,"maximum":1023,"default":2},"disconnectedHigh":{"type":"integer","minimum":0,"maximum":1023,"default":1021}},"required":["enabled","pin","dryAdc","wetAdc","disconnectedLow","disconnectedHigh"],"description":"Require disconnectedLow < dryAdc and wetAdc < disconnectedHigh; both calibration points inside rails and distinct. NodeMCU A0 voltage limit depends on board divider."})"
};
}
const DriverDescriptor& SoilMoistureDriver::descriptor() const { return metadata; }
const char* SoilMoistureDriver::validateConfiguration() const {
    return low_ < 0 || high_ > 1023 || low_ >= high_ || dry_ <= low_ || dry_ >= high_ ||
        wet_ <= low_ || wet_ >= high_ || dry_ == wet_ ? "INVALID_CALIBRATION" : nullptr;
}
bool SoilMoistureDriver::begin() {
    initialized_ = false;
    if (!enabled_) { health_ = {"DISABLED", nullptr}; return true; }
    if (const auto error = validateConfiguration()) {
        health_ = {"INVALID_CONFIGURATION", error}; return false;
    }
    initialized_ = true;
#if !DEMO_MODE
    Serial.printf("[SOIL] A0 median=7 dryAdc=%d wetAdc=%d low=%d high=%d\n", dry_, wet_, low_, high_);
#endif
    health_ = {DEMO_MODE ? "SIMULATED" : "READY", nullptr};
    return true;
}
void SoilMoistureDriver::read(SensorSamples& samples) {
    float moisture = NAN;
    if (!enabled_ || !initialized_) { samples.add("SOIL_MOISTURE", NAN); return; }
#if DEMO_MODE
    moisture = random(200, 801) / 10.0f;
#else
    std::array<int, 7> adc;
    unsigned lowCount = 0, highCount = 0;
    for (size_t i = 0; i < adc.size(); ++i) {
        if (i) delay(20);
        adc[i] = analogRead(A0);
        if (adc[i] <= low_) ++lowCount;
        if (adc[i] >= high_) ++highCount;
    }
    std::sort(adc.begin(), adc.end());
    const int median = adc[adc.size() / 2];
    // Mixed rail faults may leave a plausible median even when most reads failed.
    if (lowCount + highCount <= adc.size() / 2)
        moisture = SensorMath::soilPercent(median, dry_, wet_, low_, high_);
    Serial.printf("[SOIL] A0 median=%d dry=%d wet=%d lowCount=%u highCount=%u", median, dry_, wet_, lowCount, highCount);
    if (isfinite(moisture)) {
        Serial.printf(" | Moisture: %.1f %%\n", moisture);
    } else {
        Serial.printf(" | Moisture: unavailable (%s)\n",
            median <= low_ ? "ADC_LOW" : median >= high_ ? "ADC_HIGH" : "ADC_UNSTABLE");
    }
#endif
    samples.add("SOIL_MOISTURE", moisture);
    const bool failed = isnan(moisture);
    health_ = {failed ? "READ_ERROR" : DEMO_MODE ? "SIMULATED" : "READY", failed ? "ADC_INVALID" : nullptr};
    if (failed) Logger::log("WARN", "Soil ADC invalid; field is null");
}
void SoilMoistureDriver::logReading() {
#if DEMO_MODE
    Logger::log("SOIL", "DEMO_MODE enabled; physical sensor is not read");
#else
    if (!enabled_) { Logger::log("SOIL", "Sensor disabled"); return; }
    SensorReading reading; read(reading);
#endif
}

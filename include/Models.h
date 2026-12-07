#pragma once
#include <stdint.h>
#include <math.h>
#include <stddef.h>
#include <string.h>
constexpr size_t MAX_MEASUREMENTS = 3;
struct SensorSample { const char* measurementCode = nullptr; float value = NAN; };
struct SensorSamples {
    SensorSample values[MAX_MEASUREMENTS];
    size_t count = 0;
    bool add(const char* code, float value) {
        if (count == MAX_MEASUREMENTS) return false;
        values[count++] = {code, value}; return true;
    }
};
struct ChannelMeasurement {
    char sensorInstanceCode[65]{};
    char channelCode[65]{};
    float value = NAN;
};
struct SensorReading {
    float temperature = NAN;
    float humidity = NAN;
    float soilMoisture = NAN;
    float lightIntensity = NAN;
    float ph = NAN;
    float waterLevel = NAN;
    float batteryVoltage = NAN;
};
enum class MeasurementState { Pending, Acked };
struct Measurement {
    uint8_t schemaVersion = 1;
    uint32_t sequence = 0;
    uint64_t measuredAt = 0;
    bool timeSynced = false;
    uint32_t uptimeMs = 0;
    SensorReading reading;
    int configurationId = 0, configurationVersion = 0;
    char configurationHash[65]{};
    ChannelMeasurement measurements[MAX_MEASUREMENTS];
    size_t measurementCount = 0;
    MeasurementState state = MeasurementState::Pending;
};

#pragma once
#include <stddef.h>

struct MeasurementDefinition {
    const char* measurementCode;
    const char* defaultChannelCode;
    const char* unit;
};

struct DriverDescriptor {
    const char* driverCode;
    const char* displayName;
    const char* driverVersion;
    const char* interfaceType;
    const char* supportedBoardType;
    const MeasurementDefinition* measurements;
    size_t measurementCount;
    const char* requiredPin;
    const char* pinConstraintsJson;
    const char* configurationSchemaJson;
};

struct DriverHealth {
    const char* status;
    const char* errorCode;
};

#pragma once
#include <ArduinoJson.h>
#include "drivers/DriverRegistry.h"

namespace DriverManifest {
constexpr size_t CAPACITY = 4096;
constexpr size_t MAX_RESPONSE_BYTES = 4096;
bool build(JsonDocument& doc, const DriverRegistry& registry);
}

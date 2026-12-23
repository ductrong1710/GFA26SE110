#include "protocol/DriverManifest.h"

bool DriverManifest::build(JsonDocument& doc, const DriverRegistry& registry) {
    doc.clear();
    doc["success"] = true;
    doc["schemaVersion"] = 1;
    doc["boardType"] = "ESP8266";
    doc["firmwareVersion"] = Config::FIRMWARE_VERSION;
    doc["demoMode"] = bool(DEMO_MODE);
    auto drivers = doc.createNestedArray("drivers");
    DynamicJsonDocument schema(2048);
    for (size_t i = 0; i < registry.size(); ++i) {
        const auto& driver = registry.reported(i);
        const auto& d = driver.descriptor();
        auto item = drivers.createNestedObject();
        item["driverCode"] = d.driverCode;
        item["displayName"] = d.displayName;
        item["driverVersion"] = d.driverVersion;
        item["interfaceType"] = d.interfaceType;
        item.createNestedArray("supportedBoardTypes").add(d.supportedBoardType);
        auto measurements = item.createNestedArray("measurements");
        for (size_t j = 0; j < d.measurementCount; ++j) {
            const auto& m = d.measurements[j];
            auto value = measurements.createNestedObject();
            value["measurementCode"] = m.measurementCode;
            value["defaultChannelCode"] = m.defaultChannelCode;
            value["unit"] = m.unit;
        }
        item.createNestedArray("requiredPins").add(d.requiredPin);
        if (deserializeJson(schema, d.pinConstraintsJson)) return false;
        item["pinConstraints"].set(schema.as<JsonObjectConst>());
        if (deserializeJson(schema, d.configurationSchemaJson)) return false;
        item["configurationSchema"].set(schema.as<JsonObjectConst>());
        item["configured"] = driver.configured();
        auto health = item.createNestedObject("health");
        health["status"] = driver.health().status;
        health["errorCode"] = driver.health().errorCode;
    }
    return !doc.overflowed() && measureJson(doc) < MAX_RESPONSE_BYTES;
}

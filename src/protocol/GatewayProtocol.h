#pragma once
#include "settings/RuntimeSettings.h"
#include "protocol/MeasurementCodec.h"
namespace GatewayProtocol {
inline bool registered(JsonDocument& doc) {
    return doc["success"].is<bool>() && doc["success"].as<bool>() &&
        doc["authenticated"].is<bool>() && doc["authenticated"].as<bool>() &&
        MeasurementCodec::textEquals(doc["deviceCode"],RuntimeSettings::get().deviceCode.c_str());
}
inline void registration(JsonDocument& doc, const char* ip, uint32_t chipId) {
    doc.clear(); doc["deviceCode"] = RuntimeSettings::get().deviceCode.c_str(); doc["farmId"] = RuntimeSettings::get().farmId;
    doc["zoneId"] = RuntimeSettings::get().zoneId; doc["firmwareVersion"] = Config::FIRMWARE_VERSION;
    char chip[7];
    snprintf(chip, sizeof(chip), "%06X", static_cast<unsigned>(chipId & 0xFFFFFF));
    doc["chipId"] = chip;
    doc["deviceType"] = Config::DEVICE_TYPE; doc["ipAddress"] = ip;
}
}

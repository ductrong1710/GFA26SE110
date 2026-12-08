#pragma once
#include "settings/RuntimeSettings.h"
#include <ArduinoJson.h>
#include <stdio.h>
#include <string.h>
#include "Config.h"
#include "Models.h"
namespace MeasurementCodec {
inline void recordId(uint32_t sequence, char* out, size_t size) {
    snprintf(out, size, "%s-%lu", RuntimeSettings::get().deviceCode.c_str(), static_cast<unsigned long>(sequence));
}
inline void optional(JsonObject o, const char* key, float v) {
    if (isfinite(v)) o[key] = v; else o[key] = nullptr;
}
inline void toJson(const Measurement& r, JsonObject o) {
    char id[80]; recordId(r.sequence,id,sizeof(id));
    o["recordId"] = id; o["deviceCode"] = RuntimeSettings::get().deviceCode.c_str();
    o["sequence"] = r.sequence; o["measuredAt"] = r.measuredAt;
    o["timeSynced"] = r.timeSynced; o["uptimeMs"] = r.uptimeMs;
    o["state"] = r.state == MeasurementState::Pending ? "PENDING" : "ACKED";
    if (r.schemaVersion == 2) {
        o["schemaVersion"] = 2;
        o["configurationId"] = r.configurationId; o["configurationVersion"] = r.configurationVersion;
        o["configurationHash"] = r.configurationHash;
        auto points = o.createNestedArray("measurements");
        for (size_t i = 0; i < r.measurementCount && i < MAX_MEASUREMENTS; ++i) {
            const auto& point = r.measurements[i]; auto item = points.createNestedObject();
            item["sensorInstanceCode"] = point.sensorInstanceCode; item["channelCode"] = point.channelCode;
            optional(item, "value", point.value);
            item["qualityStatus"] = isfinite(point.value) ? "VALID" : "SENSOR_ERROR";
        }
        return;
    }
    optional(o,"temperature",r.reading.temperature); optional(o,"humidity",r.reading.humidity);
    optional(o,"soilMoisture",r.reading.soilMoisture); optional(o,"lightIntensity",r.reading.lightIntensity);
    optional(o,"ph",r.reading.ph); optional(o,"waterLevel",r.reading.waterLevel);
    optional(o,"batteryVoltage",r.reading.batteryVoltage);
}
inline bool readOptional(JsonObjectConst o, const char* key, float& value) {
    if (!o.containsKey(key)) return false;
    if (o[key].isNull()) { value = NAN; return true; }
    if (!o[key].is<float>()) return false;
    value = o[key].as<float>(); return isfinite(value) && fabsf(value) <= 1e12f;
}
inline bool textEquals(JsonVariantConst v, const char* expected) {
    if (!v.is<const char*>()) return false;
    const JsonString s = v.as<JsonString>();
    return s.size() == strlen(expected) && memcmp(s.c_str(),expected,s.size()) == 0;
}
inline bool code(JsonVariantConst value) {
    if (!value.is<const char*>()) return false;
    const auto text = value.as<JsonString>();
    if (!text.size() || text.size() > 64) return false;
    for (size_t i = 0; i < text.size(); ++i) {
        const char c = text.c_str()[i];
        if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ||
            (i && (c == '_' || c == '.' || c == ':' || c == '-')))) return false;
    }
    return true;
}
inline bool hash(JsonVariantConst value) {
    if (!value.is<const char*>() || value.as<JsonString>().size() != 64) return false;
    for (size_t i = 0; i < 64; ++i) {
        const char c = value.as<const char*>()[i];
        if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
    }
    return true;
}
inline bool fromJson(JsonObjectConst o, Measurement& r) {
    r = Measurement{};
    if (o.containsKey("schemaVersion") && (!o["schemaVersion"].is<int>() ||
        (o["schemaVersion"] != 1 && o["schemaVersion"] != 2))) return false;
    r.schemaVersion = o["schemaVersion"] | 1;
    if (!o["sequence"].is<uint32_t>() || o["sequence"].as<uint32_t>() == 0 ||
        !o["measuredAt"].is<uint64_t>() || !o["uptimeMs"].is<uint32_t>() || !o["timeSynced"].is<bool>()) return false;
    r.sequence = o["sequence"]; r.measuredAt = o["measuredAt"];
    r.uptimeMs = o["uptimeMs"]; r.timeSynced = o["timeSynced"];
    char id[80]; recordId(r.sequence,id,sizeof(id));
    if (!textEquals(o["recordId"],id) || !textEquals(o["deviceCode"],RuntimeSettings::get().deviceCode.c_str()) ||
        !textEquals(o["state"],"PENDING")) return false;
    if (r.timeSynced ? (r.measuredAt < 1577836800ULL || r.measuredAt > 4102444800ULL) : r.measuredAt != 0) return false;
    if (r.schemaVersion == 2) {
        if (!o["configurationId"].is<int>() || o["configurationId"].as<int>() <= 0 ||
            !o["configurationVersion"].is<int>() || o["configurationVersion"].as<int>() <= 0 || !hash(o["configurationHash"])) return false;
        r.configurationId = o["configurationId"]; r.configurationVersion = o["configurationVersion"];
        strcpy(r.configurationHash, o["configurationHash"]);
        auto points = o["measurements"].as<JsonArrayConst>();
        if (points.isNull() || !points.size() || points.size() > MAX_MEASUREMENTS) return false;
        for (JsonObjectConst item : points) {
            if (item.isNull() || item.size() != 4 || !code(item["sensorInstanceCode"]) || !code(item["channelCode"])) return false;
            auto& point = r.measurements[r.measurementCount];
            if (!readOptional(item, "value", point.value) || !textEquals(item["qualityStatus"], isfinite(point.value) ? "VALID" : "SENSOR_ERROR")) return false;
            strcpy(point.sensorInstanceCode, item["sensorInstanceCode"]); strcpy(point.channelCode, item["channelCode"]);
            for (size_t j = 0; j < r.measurementCount; ++j)
                if (!strcmp(r.measurements[j].channelCode, point.channelCode)) return false;
            ++r.measurementCount;
        }
        return true;
    }
    return readOptional(o,"temperature",r.reading.temperature) && readOptional(o,"humidity",r.reading.humidity) &&
        readOptional(o,"soilMoisture",r.reading.soilMoisture) && readOptional(o,"lightIntensity",r.reading.lightIntensity) &&
        readOptional(o,"ph",r.reading.ph) && readOptional(o,"waterLevel",r.reading.waterLevel) &&
        readOptional(o,"batteryVoltage",r.reading.batteryVoltage);
}
}

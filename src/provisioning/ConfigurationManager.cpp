#include "settings/RuntimeSettings.h"
#include "provisioning/ConfigurationManager.h"
#include "provisioning/Crypto.h"
#include "protocol/MeasurementCodec.h"
#include <Arduino.h>
#include <memory>
#include <new>
#include <cstring>

namespace {
constexpr const char* Active = "/node-config.json";
constexpr const char* Staged = "/node-config.staged";
bool text(JsonVariantConst value, const char* expected) {
    return value.is<const char*>() && value.as<JsonString>().size() == strlen(expected) && strcmp(value.as<const char*>(), expected) == 0;
}
bool positive(JsonVariantConst value) { return value.is<int>() && value.as<int>() > 0; }
bool pin(JsonVariantConst value, int number) {
    const std::string expected = "GPIO" + std::to_string(number);
    const std::string canonical = std::to_string(number);
    return text(value, canonical.c_str()) || text(value, expected.c_str());
}
}
bool ConfigurationManager::decode(const std::string& envelope, JsonDocument& doc) {
    return envelope.size() <= 6144 && envelope.find('\0') == std::string::npos &&
        !deserializeJson(doc, envelope.c_str(), envelope.size(), DeserializationOption::NestingLimit(3)) &&
        !doc.overflowed() && doc.is<JsonObject>() && doc.size() == 5 &&
        doc["schemaVersion"].is<int>() && doc["schemaVersion"] == 1 && positive(doc["configurationId"]) && positive(doc["version"]) &&
        doc["payloadJson"].is<const char*>() && doc["payloadJson"].as<JsonString>().size() == strlen(doc["payloadJson"].as<const char*>()) &&
        doc["payloadHash"].is<const char*>() && doc["payloadHash"].as<JsonString>().size() == 64;
}
std::string ConfigurationManager::requestMessage(JsonVariantConst body, const std::string& nonce) {
    return std::string("PUT\n") + RuntimeSettings::get().deviceCode.c_str() + "\n" + nonce + "\n" + std::to_string(body["configurationId"].as<int>()) + "\n" +
        std::to_string(body["version"].as<int>()) + "\n" + body["payloadHash"].as<const char*>() + "\n" + body["payloadJson"].as<const char*>();
}
const char* ConfigurationManager::validate(JsonDocument& doc, Settings& settings, bool restoring) {
    const std::string raw = doc["payloadJson"].as<const char*>();
    if (raw.size() > 4096) return "PAYLOAD_TOO_LARGE";
    if (!ProvisionCrypto::equal(ProvisionCrypto::hash(raw), doc["payloadHash"].as<const char*>())) return "HASH_MISMATCH";
    // deserializeJson clears the envelope. All metadata and payload bytes
    // needed afterwards are already owned by the caller or by raw.
    if (deserializeJson(doc, raw.c_str(), raw.size(), DeserializationOption::NestingLimit(8)) || doc.overflowed()) return "INVALID_PAYLOAD";
    if (!doc["schemaVersion"].is<int>() || doc["schemaVersion"] != 1 || !doc["farmId"].is<int>() || doc["farmId"] != RuntimeSettings::get().farmId ||
        !doc["zoneId"].is<int>() || doc["zoneId"] != RuntimeSettings::get().zoneId || !doc["sensorNodeId"].is<int>() || doc["sensorNodeId"] != RuntimeSettings::get().nodeId ||
        !text(doc["sensorNodeCode"], RuntimeSettings::get().deviceCode.c_str()) || !positive(doc["sensorGatewayId"])) return "WRONG_TARGET";
    // Only restore the exact known predecessor; new requests must target this build.
    const bool legacyRestore = restoring && text(doc["firmwareVersion"], "1.2.0");
    if (!text(doc["boardType"], "ESP8266") || (!text(doc["firmwareVersion"], Config::FIRMWARE_VERSION) && !legacyRestore)) return "CAPABILITY_MISMATCH";
    if (doc.containsKey("measurementSchemaVersion") && (!doc["measurementSchemaVersion"].is<int>() ||
        (doc["measurementSchemaVersion"] != 1 && doc["measurementSchemaVersion"] != 2))) return "UNSUPPORTED_CONFIGURATION";
    settings.dynamic = doc["measurementSchemaVersion"] == 2;
    if (legacyRestore && settings.dynamic) return "CAPABILITY_MISMATCH";
    JsonArrayConst sensors = doc["sensors"].as<JsonArrayConst>();
    if (sensors.isNull() || sensors.size() == 0 || sensors.size() > (settings.dynamic ? 3u : 2u)) return "UNSUPPORTED_CONFIGURATION";
    settings.dht = false; settings.soil = false;
    unsigned dhtCount = 0; bool soilSeen = false; uint32_t interval = 0;
    for (JsonObjectConst sensor : sensors) {
        if (!text(sensor["driverVersion"], "1.0.0")) return "UNSUPPORTED_DRIVER";
        if (!sensor["samplingIntervalMs"].is<uint32_t>()) return "UNSUPPORTED_CONFIGURATION";
        const uint32_t rate = sensor["samplingIntervalMs"];
        if (rate < 2000 || rate > 86400000 || (interval && interval != rate)) return "UNSUPPORTED_CONFIGURATION";
        interval = rate;
        JsonObjectConst cfg = sensor["configuration"].as<JsonObjectConst>();
        JsonObjectConst channels = sensor["channels"].as<JsonObjectConst>();
        JsonObjectConst pins = sensor["pins"].as<JsonObjectConst>();
        if (cfg.isNull() || channels.isNull() || pins.isNull() || !cfg["enabled"].is<bool>()) return "UNSUPPORTED_CONFIGURATION";
        if (!sensor["driverCode"].is<const char*>()) return "UNSUPPORTED_DRIVER";
        const auto driver = drivers_.find(sensor["driverCode"]);
        if (!driver) return "UNSUPPORTED_DRIVER";
        const auto& descriptor = driver->descriptor();
        if (channels.size() != descriptor.measurementCount) return "UNSUPPORTED_CONFIGURATION";
        if (settings.dynamic && !MeasurementCodec::code(sensor["serial"])) return "UNSUPPORTED_CONFIGURATION";
        const size_t firstBinding = settings.bindingCount;
        const bool isDht = text(sensor["driverCode"], "DHT11");
        if (isDht && ++dhtCount > (settings.dynamic ? 2u : 1u)) return "UNSUPPORTED_CONFIGURATION";
        if (settings.dynamic && sensor["serialId"].is<int>()) {
            for (JsonObjectConst other : sensors) {
                if (other == sensor) break;
                if (other["serialId"] == sensor["serialId"]) return "UNSUPPORTED_CONFIGURATION";
            }
        }
        size_t instance = 0;
        while (instance < drivers_.size() && drivers_.at(instance) != driver) ++instance;
        if (isDht && dhtCount == 2) instance = drivers_.size();
        for (size_t m = 0; m < descriptor.measurementCount; ++m) {
            const auto& definition = descriptor.measurements[m];
            const auto channel = channels[definition.measurementCode];
            if (settings.dynamic ? !MeasurementCodec::code(channel) : !text(channel, definition.defaultChannelCode)) return "UNSUPPORTED_CONFIGURATION";
            if (!settings.dynamic) continue;
            if (settings.bindingCount == MAX_MEASUREMENTS) return "UNSUPPORTED_CONFIGURATION";
            for (size_t j = 0; j < settings.bindingCount; ++j) {
                const auto& old = settings.bindings[j];
                if (!strcmp(old.channel, channel)) return "UNSUPPORTED_CONFIGURATION";
                if (j < firstBinding && !strcmp(old.serial, sensor["serial"])) return "UNSUPPORTED_CONFIGURATION";
            }
            auto& binding = settings.bindings[settings.bindingCount++];
            binding.driverIndex = instance;
            binding.measurementCode = definition.measurementCode;
            strcpy(binding.serial, sensor["serial"]); strcpy(binding.channel, channel);
        }
        if (isDht) {
            if (cfg.size() != 2 || !cfg["pin"].is<int>() || pins.size() != 1) return "UNSUPPORTED_CONFIGURATION";
            const int gpio = cfg["pin"];
            if (!(gpio == 4 || gpio == 5 || gpio == 12 || gpio == 13 || gpio == 14) || !pin(pins["data"], gpio)) return "UNSUPPORTED_CONFIGURATION";
            if (dhtCount == 1) {
                settings.dht = cfg["enabled"]; settings.pin = static_cast<uint8_t>(gpio);
            } else {
                if (settings.pin == gpio) return "UNSUPPORTED_CONFIGURATION";
                settings.secondDht = cfg["enabled"]; settings.secondPin = static_cast<uint8_t>(gpio);
            }
        } else if (text(sensor["driverCode"], "SOIL_MOISTURE")) {
            if (soilSeen ||
                cfg.size() != 6 || !text(cfg["pin"], "A0") || pins.size() != 1 || !text(pins["adc"], "A0")) return "UNSUPPORTED_CONFIGURATION";
            for (const auto key : {"dryAdc", "wetAdc", "disconnectedLow", "disconnectedHigh"})
                if (!cfg[key].is<int>() || cfg[key].as<int>() < 0 || cfg[key].as<int>() > 1023) return "UNSUPPORTED_CONFIGURATION";
            settings.dry = cfg["dryAdc"]; settings.wet = cfg["wetAdc"]; settings.low = cfg["disconnectedLow"]; settings.high = cfg["disconnectedHigh"];
            if (settings.dry <= settings.low || settings.wet <= settings.low || settings.dry >= settings.high ||
                settings.wet >= settings.high || settings.dry == settings.wet) return "UNSUPPORTED_CONFIGURATION";
            soilSeen = true; settings.soil = cfg["enabled"];
        } else return "UNSUPPORTED_DRIVER";
    }
    settings.interval = interval;
    return nullptr;
}
bool ConfigurationManager::initialize(const Settings& config) {
    return drivers_.configure(config.dht, config.pin, config.soil, config.dry, config.wet, config.low, config.high,
                              config.secondDht, config.secondPin);
}
bool ConfigurationManager::begin() {
    ready_ = false;
    auto bytes = std::unique_ptr<char[]>(new (std::nothrow) char[6145]); size_t length = 0;
    if (!bytes) { current_.status = "ERROR"; current_.error = "STORAGE_FAILURE"; return false; }
    const auto read = store_.read(Active, bytes.get(), 6144, length);
    if (read == ReadResult::Missing) { ready_ = initialize(settings_); return ready_; }
    if (read != ReadResult::Ok) { current_.status = "ERROR"; current_.error = "STORAGE_FAILURE"; return false; }
    const std::string raw(bytes.get(), length);
    bytes.reset();
    DynamicJsonDocument envelope(workspaceBytes(length));
    if (!decode(raw, envelope)) { current_.status = "ERROR"; current_.error = "STORAGE_FAILURE"; return false; }
    current_ = {envelope["configurationId"], envelope["version"], envelope["payloadHash"].as<const char*>(), "ERROR", "APPLY_FAILED"};
    Settings next;
    if (const auto error = validate(envelope, next, true)) { current_.error = error; return false; }
    if (!initialize(next)) return false;
    settings_ = next; ready_ = true; current_.status = "APPLIED"; current_.error.clear(); return true;
}
bool ConfigurationManager::sample(Measurement& record) {
    if (!ready_) return false;
    record.reset();
    if (!settings_.dynamic) { record.reading = drivers_.read(); return true; }
    record.schemaVersion = 2; record.configurationId = current_.id; record.configurationVersion = current_.version;
    strcpy(record.configurationHash, current_.hash.c_str());
    for (size_t d = 0; d < drivers_.instanceCount(); ++d) {
        auto driver = drivers_.instance(d);
        if (!driver->configured()) continue;
        SensorSamples samples; driver->read(samples);
        for (size_t b = 0; b < settings_.bindingCount; ++b) {
            const auto& binding = settings_.bindings[b];
            if (binding.driverIndex != d) continue;
            auto& point = record.measurements[record.measurementCount++];
            strcpy(point.sensorInstanceCode, binding.serial); strcpy(point.channelCode, binding.channel);
            for (size_t s = 0; s < samples.count; ++s)
                if (samples.values[s].measurementCode && !strcmp(samples.values[s].measurementCode, binding.measurementCode))
                    point.value = samples.values[s].value;
            if (!isfinite(point.value) || fabsf(point.value) > 1e12f) point.value = NAN;
        }
    }
    lastRead_ = millis(); sampled_ = true; waiting_ = false;
    return record.measurementCount > 0;
}
ProvisioningResult ConfigurationManager::apply(const std::string& raw) {
    Settings next;
    ProvisioningResult result;
    {
        DynamicJsonDocument envelope(workspaceBytes(raw.size()));
        if (!decode(raw, envelope)) return {0, 0, "", "ERROR", "INVALID_PAYLOAD"};
        result = {envelope["configurationId"], envelope["version"], envelope["payloadHash"].as<const char*>(), "ERROR", ""};
        if (!ready_) { result.error = "STORAGE_FAILURE"; return result; }
        if (result.id < current_.id || (result.id == current_.id && (result.version != current_.version || result.hash != current_.hash))) {
            result.error = "STALE_CONFIGURATION"; return result;
        }
        if (const auto error = validate(envelope, next)) { result.error = error; return result; }
    }
    if (result.id == current_.id) return current_;
    if (store_.freeBytes() < Config::MIN_FREE_STORAGE_BYTES + raw.size() * 3 || !store_.writeAtomic(Staged, raw.data(), raw.size())) {
        result.error = "STORAGE_FAILURE"; return result;
    }
    auto bytes = std::unique_ptr<char[]>(new (std::nothrow) char[raw.size()]); size_t length = 0;
    if (!bytes) { result.error = "STORAGE_FAILURE"; return result; }
    if (store_.read(Staged, bytes.get(), raw.size(), length) != ReadResult::Ok || length != raw.size() || memcmp(bytes.get(), raw.data(), length)) {
        result.error = "STORAGE_FAILURE"; return result;
    }
    bytes.reset();
    if (!initialize(next)) {
        ready_ = initialize(settings_); result.error = "APPLY_FAILED"; return result;
    }
    if (!store_.writeAtomic(Active, raw.data(), raw.size())) {
        ready_ = initialize(settings_); result.error = "STORAGE_FAILURE"; return result;
    }
    settings_ = next; result.status = "APPLIED"; result.error.clear(); current_ = result;
    return result;
}

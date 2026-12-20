#include "settings/DeviceSettings.h"
#include "Config.h"
#include <ArduinoJson.h>
#include <cstring>
#include <memory>
#include <new>

namespace {
constexpr const char* Active = "/device-settings.json";
constexpr const char* Staged = "/device-settings.staged";
constexpr size_t MaxBytes = 2048;
bool printable(const std::string& value, size_t min, size_t max) {
    if (value.size() < min || value.size() > max) return false;
    for (unsigned char c : value) if (c < 32 || c > 126) return false;
    return true;
}
bool alnum(char c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'); }
bool validUrl(const std::string& url) {
    if (!printable(url,8,192) || url.compare(0,7,"http://") || url.find_first_of(" @?#\\") != std::string::npos) return false;
    const auto end = url.find('/',7);
    const std::string authority = url.substr(7,end == std::string::npos ? end : end - 7);
    const auto colon = authority.find(':');
    const std::string host = authority.substr(0,colon);
    if (host.empty() || host.size() > 253) return false;
    size_t label = 0;
    for (size_t i = 0; i < host.size(); ++i) {
        const char c = host[i];
        if (c == '.') { if (!label || host[i-1] == '-') return false; label = 0; }
        else { if ((!alnum(c) && c != '-') || (!label && c == '-') || ++label > 63) return false; }
    }
    if (!label || host.back() == '-') return false;
    if (colon != std::string::npos) {
        const auto port = authority.substr(colon+1);
        if (port.empty() || port.size() > 5) return false;
        unsigned number = 0;
        for (char c : port) { if (c < '0' || c > '9') return false; number = number * 10 + c - '0'; }
        if (!number || number > 65535) return false;
    }
    return true;
}
uint32_t crc32(const std::string& raw) {
    uint32_t crc = 0xffffffffU;
    for (unsigned char c : raw) {
        crc ^= c;
        for (int bit = 0; bit < 8; ++bit) crc = (crc >> 1) ^ (0xedb88320U & (0U - (crc & 1U)));
    }
    return ~crc;
}
void encodeData(JsonObject out, const DeviceSettingsData& d) {
    out["deviceCode"] = d.deviceCode; out["nodeId"] = d.nodeId;
    out["farmId"] = d.farmId; out["zoneId"] = d.zoneId;
    out["gatewaySsid"] = d.gatewaySsid; out["gatewayPassword"] = d.gatewayPassword;
    out["gatewayBaseUrl"] = d.gatewayBaseUrl; out["deviceSecret"] = d.deviceSecret;
    out["provisioningSecret"] = d.provisioningSecret;
    if (d.storageNode) { out["storageNode"] = d.storageNode; out["sequenceFloor"] = d.sequenceFloor; }
}
bool decode(const char* bytes, size_t size, DeviceSettingsData& d) {
    DynamicJsonDocument doc(4096);
    if (deserializeJson(doc,bytes,size,DeserializationOption::NestingLimit(2)) || doc.overflowed() ||
        !doc.is<JsonObject>() || doc.size() != 3 || !doc["schemaVersion"].is<int>() || doc["schemaVersion"] != 1 ||
        !doc["crc32"].is<uint32_t>() || !doc["settings"].is<JsonObject>()) return false;
    // Files are emitted canonically; reject duplicate keys, trailing bytes and NULs.
    std::string serialized; serializeJson(doc,serialized);
    if (serialized.size() != size || memcmp(serialized.data(),bytes,size)) return false;
    auto obj = doc["settings"].as<JsonObjectConst>();
    if (obj.size() != 9 && obj.size() != 11) return false;
    d.storageNode = 0; d.sequenceFloor = 0;
    if (obj.size() == 11) {
        if (!obj["storageNode"].is<int>() || obj["storageNode"].as<int>() <= 0 ||
            obj["storageNode"] != obj["nodeId"] || !obj["sequenceFloor"].is<uint32_t>()) return false;
        d.storageNode = obj["storageNode"]; d.sequenceFloor = obj["sequenceFloor"];
    }
    for (const char* key : {"deviceCode", "gatewaySsid", "gatewayPassword", "gatewayBaseUrl", "deviceSecret", "provisioningSecret"})
        if (!obj[key].is<const char*>() || obj[key].as<JsonString>().size() != strlen(obj[key].as<const char*>())) return false;
    for (const char* key : {"nodeId", "farmId", "zoneId"}) if (!obj[key].is<int>()) return false;
    d.deviceCode = obj["deviceCode"].as<const char*>(); d.nodeId = obj["nodeId"]; d.farmId = obj["farmId"]; d.zoneId = obj["zoneId"];
    d.gatewaySsid = obj["gatewaySsid"].as<const char*>(); d.gatewayPassword = obj["gatewayPassword"].as<const char*>();
    d.gatewayBaseUrl = obj["gatewayBaseUrl"].as<const char*>(); d.deviceSecret = obj["deviceSecret"].as<const char*>();
    d.provisioningSecret = obj["provisioningSecret"].as<const char*>();
    if (DeviceSettings::validate(d)) return false;
    DynamicJsonDocument canonical(2048); encodeData(canonical.to<JsonObject>(),d);
    std::string payload; serializeJson(canonical,payload);
    return !canonical.overflowed() && crc32(payload) == doc["crc32"].as<uint32_t>();
}
bool anyFile(const char*, void* found) { *static_cast<bool*>(found) = true; return true; }
}
const char* DeviceSettings::validate(const DeviceSettingsData& d) {
    if (d.deviceCode.empty() || d.deviceCode.size() > 64 || !alnum(d.deviceCode[0])) return "INVALID_DEVICE_CODE";
    for (char c : d.deviceCode) if (!alnum(c) && c != '_' && c != '-' && c != '.' && c != ':') return "INVALID_DEVICE_CODE";
    if (d.nodeId <= 0 || d.farmId <= 0 || d.zoneId <= 0) return "INVALID_IDENTITY";
    if (!printable(d.gatewaySsid,1,32)) return "INVALID_GATEWAY_SSID";
    if (!printable(d.gatewayPassword,8,63)) return "INVALID_GATEWAY_PASSWORD";
    if (!validUrl(d.gatewayBaseUrl)) return "INVALID_GATEWAY_URL";
    // HTTP header parsing trims boundary spaces, so these tokens cannot authenticate.
    if (!printable(d.deviceSecret,1,128) || d.deviceSecret.front() == ' ' || d.deviceSecret.back() == ' ') return "INVALID_DEVICE_SECRET";
    if (!printable(d.provisioningSecret,32,128)) return "INVALID_PROVISIONING_SECRET";
    if (d.deviceSecret == d.provisioningSecret || d.gatewayPassword == d.provisioningSecret || d.deviceSecret == d.gatewayPassword) return "SECRETS_MUST_DIFFER";
    return nullptr;
}
DeviceSettingsState DeviceSettings::begin() {
    state_ = DeviceSettingsState::StorageError;
    auto bytes = std::unique_ptr<char[]>(new (std::nothrow) char[MaxBytes]);
    if (!bytes) return state_;
    size_t size = 0;
    const auto status = store_.read(Active,bytes.get(),MaxBytes,size);
    if (status == ReadResult::Error) return state_;
    if (status == ReadResult::Ok) {
        DeviceSettingsData next;
        if (!decode(bytes.get(),size,next)) return state_ = DeviceSettingsState::Corrupt;
        data_ = next; return state_ = DeviceSettingsState::Ready;
    }
    for (const char* path : {"/identity", "/identity.tmp", "/sequence0", "/sequence1", "/sequence0.tmp", "/sequence1.tmp", "/node-config.json", "/node-config.json.tmp", "/node-config.staged", "/node-config.staged.tmp"}) {
        const auto read = store_.read(path,bytes.get(),MaxBytes,size);
        if (read == ReadResult::Error) return state_;
        if (read == ReadResult::Ok) return state_ = DeviceSettingsState::LegacyLocked;
    }
    bool found = false;
    if (!store_.visit("/pending",anyFile,&found) || !store_.visit("/acked",anyFile,&found)) return state_;
    return state_ = found ? DeviceSettingsState::LegacyLocked : DeviceSettingsState::Missing;
}
const char* DeviceSettings::save(const DeviceSettingsData& next) {
    if (state_ != DeviceSettingsState::Missing && state_ != DeviceSettingsState::Ready) return "SETTINGS_LOCKED";
    if (const auto error = validate(next)) return error;
    if (state_ == DeviceSettingsState::Ready && (next.deviceCode != data_.deviceCode || next.nodeId != data_.nodeId || next.farmId != data_.farmId || next.zoneId != data_.zoneId)) return "IDENTITY_LOCKED";
    DeviceSettingsData copy = next;
    copy.storageNode = data_.storageNode; copy.sequenceFloor = data_.sequenceFloor;
    return persist(copy);
}
const char* DeviceSettings::reassign(const DeviceSettingsData& next) {
    if (state_ != DeviceSettingsState::Ready || next.nodeId <= data_.nodeId || next.deviceCode == data_.deviceCode ||
        next.storageNode != next.nodeId || next.sequenceFloor < data_.sequenceFloor || validate(next))
        return "INVALID_REDEPLOYMENT";
    return persist(next);
}
const char* DeviceSettings::persist(const DeviceSettingsData& next) {
    auto bytes = std::unique_ptr<char[]>(new (std::nothrow) char[MaxBytes]);
    if (!bytes) return "STORAGE_FAILURE";
    size_t size = 0; DeviceSettingsData checked;
    if (state_ == DeviceSettingsState::Missing) {
        // Recheck evidence before the first commit, including files created since begin().
        if (begin() != DeviceSettingsState::Missing) return "SETTINGS_LOCKED";
    } else {
        const auto read = store_.read(Active,bytes.get(),MaxBytes,size);
        if (read == ReadResult::Error) { state_ = DeviceSettingsState::StorageError; return "STORAGE_FAILURE"; }
        if (read != ReadResult::Ok || !decode(bytes.get(),size,checked) || checked.deviceCode != data_.deviceCode ||
            checked.nodeId != data_.nodeId || checked.farmId != data_.farmId || checked.zoneId != data_.zoneId ||
            checked.storageNode != data_.storageNode || checked.sequenceFloor != data_.sequenceFloor ||
            checked.provisioningSecret != data_.provisioningSecret || checked.deviceSecret != data_.deviceSecret) {
            state_ = DeviceSettingsState::Corrupt; return "SETTINGS_LOCKED";
        }
    }
    DynamicJsonDocument doc(4096); doc["schemaVersion"] = 1;
    encodeData(doc.createNestedObject("settings"),next);
    std::string payload; serializeJson(doc["settings"],payload);
    doc["crc32"] = crc32(payload);
    std::string raw; serializeJson(doc,raw);
    if (doc.overflowed() || raw.size() > MaxBytes) return "INVALID_SETTINGS";
    if (store_.freeBytes() < Config::MIN_FREE_STORAGE_BYTES + raw.size() * 3) return "STORAGE_FAILURE";
    if (!store_.writeAtomic(Staged,raw.data(),raw.size())) return "STORAGE_FAILURE";
    if (store_.read(Staged,bytes.get(),MaxBytes,size) != ReadResult::Ok || size != raw.size() ||
        memcmp(bytes.get(),raw.data(),size) || !decode(bytes.get(),size,checked)) return "STORAGE_FAILURE";
    if (!store_.writeAtomic(Active,raw.data(),raw.size())) return "STORAGE_FAILURE";
    if (store_.read(Active,bytes.get(),MaxBytes,size) != ReadResult::Ok || size != raw.size() || memcmp(bytes.get(),raw.data(),size)) {
        state_ = DeviceSettingsState::StorageError; return "STORAGE_FAILURE";
    }
    data_ = checked; state_ = DeviceSettingsState::Ready;
    return nullptr;
}

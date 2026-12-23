#include "settings/RuntimeSettings.h"
#include "network/ApiServer.h"
#include "network/HttpBounds.h"
#include "Credentials.h"
#include "protocol/MeasurementCodec.h"
#include "protocol/JsonSafety.h"
#include "protocol/DriverManifest.h"
#include "ErrorCodes.h"
#include "Logger.h"
#include <ESP8266WiFi.h>
#include "provisioning/Crypto.h"
extern "C" {
#include <user_interface.h>
}

void ApiServer::begin() {
    if (routesReady_) { server_.begin(); return; }
    routesReady_ = true;
    server_.collectHeaders("X-Device-Code","X-Device-Token","X-Gateway-Code","X-Gateway-Token","Content-Type","Content-Length","Transfer-Encoding", "X-Provisioning-Signature", "X-Provisioning-Nonce");
    server_.on("/api/node/info",HTTP_GET,[this]() { if (authenticate()) info(); });
    server_.on("/api/node/data",HTTP_GET,[this]() { if (authenticate()) data(); });
    server_.on("/api/node/ack",HTTP_POST,[this]() { if (authenticate() && body()) ack(); });
    server_.on("/api/node/health",HTTP_GET,[this]() { if (authenticate()) health(); });
    server_.on("/api/node/time",HTTP_POST,[this]() { if (authenticate() && body()) setTime(); });
    server_.on("/api/node/drivers",HTTP_GET,[this]() { if (authenticate()) drivers(); });
    server_.on("/api/node/installation-sample",HTTP_POST,[this]() {
        if (provisioningAuth() && body()) installationSample();
    });
    server_.on("/api/node/config",HTTP_GET,[this]() { configuration(false); });
    server_.on("/api/node/config",HTTP_PUT,[this]() { configuration(true); });
    if (settings_) {
        server_.on("/api/node/rebind",HTTP_GET,[this]() { rebind(false); });
        server_.on("/api/node/rebind",HTTP_PUT,[this]() { rebind(true); });
    }
    server_.onNotFound([this]() { error(404,"NOT_FOUND","Endpoint not found"); });
    server_.begin(); Logger::log("API","HTTP server started on port 80");
}
namespace {
std::string deploymentIdentity(const DeviceSettingsData& d) {
    return d.deviceCode + "\n" + std::to_string(d.nodeId) + "\n" +
        std::to_string(d.farmId) + "\n" + std::to_string(d.zoneId);
}
}
void ApiServer::rebind(bool write) {
    const auto& current = RuntimeSettings::get();
    const auto& key = current.provisioningSecret;
    const std::string nonce = server_.header("X-Provisioning-Nonce").c_str();
    const std::string signature = server_.header("X-Provisioning-Signature").c_str();
    if (!settings_ || restart_ || !queue_.healthy() || settings_->state() != DeviceSettingsState::Ready ||
        key.size() < 32 || key == current.deviceSecret || key == Secrets::GATEWAY_TOKEN ||
        nonce.size() != 32 || nonce.find_first_not_of("0123456789abcdef") != std::string::npos ||
        server_.header("X-Device-Code") != current.deviceCode.c_str() ||
        server_.header("X-Device-Token") != current.deviceSecret.c_str() || !authenticate()) {
        error(401,ErrorCodes::UNAUTHORIZED,"Rebind credentials required"); return;
    }
    const std::string source = deploymentIdentity(current);
    if (!write) {
        if (!ProvisionCrypto::equal(signature,ProvisionCrypto::sign(key,"REQUEST\n" + nonce + "\n" + source))) {
            error(401,ErrorCodes::UNAUTHORIZED,"Invalid rebind signature"); return;
        }
        unsigned char bytes[32];
        if (os_get_random(bytes,sizeof(bytes)) != 0) { error(503,ErrorCodes::INTERNAL_ERROR,"Entropy unavailable"); return; }
        transferChallenge_ = ProvisionCrypto::hex(bytes);
        challengeAt_ = millis();
        const auto proof = ProvisionCrypto::sign(key,"CHALLENGE\n" + signature + "\n" + transferChallenge_);
        doc_.clear(); doc_["challenge"] = transferChallenge_.c_str(); doc_["signature"] = proof.c_str(); send(); return;
    }
    if (transferChallenge_.empty() || uint32_t(millis()-challengeAt_) >= 30000 || ESP.getFreeHeap() < 22000) {
        error(409,ErrorCodes::INVALID_REQUEST,"Rebind challenge unavailable"); return;
    }
    if (!body()) return;
    if (doc_.size() != 4 || !doc_["deviceCode"].is<const char*>() ||
        doc_["deviceCode"].as<JsonString>().size() != strlen(doc_["deviceCode"].as<const char*>()) ||
        !doc_["nodeId"].is<int>() || !doc_["farmId"].is<int>() || !doc_["zoneId"].is<int>()) {
        error(400,ErrorCodes::INVALID_REQUEST,"Invalid rebind scope"); return;
    }
    DeviceSettingsData next = current;
    next.deviceCode = doc_["deviceCode"].as<const char*>();
    next.storageNode = next.nodeId = doc_["nodeId"].as<int>();
    next.farmId = doc_["farmId"]; next.zoneId = doc_["zoneId"];
    next.sequenceFloor = queue_.reservedThrough();
    const auto scope = source + "\n" + deploymentIdentity(next);
    const auto expected = ProvisionCrypto::sign(key,"REBIND\n" + nonce + "\n" + transferChallenge_ + "\n" + scope);
    if (!ProvisionCrypto::equal(signature,expected)) { error(401,ErrorCodes::UNAUTHORIZED,"Invalid rebind signature"); return; }
    transferChallenge_.clear();
    next.deviceSecret = ProvisionCrypto::sign(key,"TOKEN\n" + scope);
    next.provisioningSecret = ProvisionCrypto::sign(key,"PROVISIONING\n" + scope);
    if (const char* reason = settings_->reassign(next)) {
        error(409,ErrorCodes::INVALID_REQUEST,reason); return;
    }
    restart_ = true;
    const auto receipt = ProvisionCrypto::sign(next.provisioningSecret,"COMMITTED\n" + signature);
    doc_.clear(); doc_["success"] = true; doc_["signature"] = receipt.c_str(); send();
}

bool ApiServer::provisioningAuth() {
    const std::string& key = RuntimeSettings::get().provisioningSecret;
    if (!configuration_ || key.size() < 32 || key.size() > 128 || key == RuntimeSettings::get().deviceSecret.c_str() || key == Secrets::GATEWAY_TOKEN ||
        server_.header("X-Device-Code") != RuntimeSettings::get().deviceCode.c_str() || !strlen(RuntimeSettings::get().deviceSecret.c_str()) ||
        server_.header("X-Device-Token") != RuntimeSettings::get().deviceSecret.c_str() || !authenticate()) {
        error(401, ErrorCodes::UNAUTHORIZED, "Provisioning credentials required"); return false;
    }
    return true;
}

void ApiServer::installationSample() {
    const auto& settings = RuntimeSettings::get();
    const auto current = configuration_->current();
    const std::string nonce = server_.header("X-Provisioning-Nonce").c_str();
    if (nonce.size() != 32 || nonce.find_first_not_of("0123456789abcdef") != std::string::npos ||
        !doc_["cursor"].is<uint32_t>() || !doc_["expiresAt"].is<uint32_t>() || doc_.size() != 2) {
        error(400, ErrorCodes::INVALID_REQUEST, "Invalid sample request"); return;
    }
    const uint32_t cursor = doc_["cursor"], expires = doc_["expiresAt"];
    const std::string message = "GROUND\n" + settings.deviceCode + "\n" + nonce + "\n" +
        std::to_string(current.id) + "\n" + std::to_string(current.version) + "\n" + current.hash + "\n" +
        std::to_string(cursor) + "\n" + std::to_string(expires);
    const auto signature = ProvisionCrypto::sign(settings.provisioningSecret, message);
    if (!ProvisionCrypto::equal(server_.header("X-Provisioning-Signature").c_str(), signature)) {
        error(401, ErrorCodes::UNAUTHORIZED, "Invalid sample signature"); return;
    }
    const uint32_t now = millis();
    time_.update(now);
    if (!configuration_->ready() || !configuration_->dynamic() || current.status != "APPLIED" ||
        !time_.synced() || expires <= time_.unixTime() || expires > time_.unixTime() + 30) {
        error(409, ErrorCodes::INVALID_REQUEST, "Check configuration and clock"); return;
    }
    // Cursor is consumed once, including across reboots. A concurrent scheduled
    // read or cached DHT value requires a new online authorization on the Pi.
    if (cursor != queue_.sequenceCursor() || !configuration_->freshReadAvailable(now)) {
        if (cursor == queue_.sequenceCursor()) configuration_->awaitDirectRead(now);
        doc_.clear(); doc_["busy"] = true; send(); return;
    }
    Measurement sample;
    if (!configuration_->sample(sample) || queue_.assignSequence(sample) != SaveResult::Saved) {
        error(503, ErrorCodes::STORAGE_ERROR, "Cannot allocate sample identity"); return;
    }
    sample.uptimeMs = now; sample.timeSynced = true; sample.measuredAt = time_.unixTime();
    doc_.clear(); MeasurementCodec::toJson(sample, doc_.to<JsonObject>());
    if (doc_.overflowed() || measureJson(doc_) >= sizeof(output_)) {
        error(500, ErrorCodes::INTERNAL_ERROR, "Sample too large"); return;
    }
    serializeJson(doc_, output_, sizeof(output_));
    const std::string raw(output_);
    const auto proof = ProvisionCrypto::sign(settings.provisioningSecret, "SAMPLE\n" + signature + "\n" + raw);
    doc_.clear(); doc_["recordJson"] = raw.c_str(); doc_["signature"] = proof.c_str(); send();
}

void ApiServer::configuration(bool write) {
    if (!provisioningAuth()) return;
    const auto& key = RuntimeSettings::get().provisioningSecret;
    const std::string signature = server_.header("X-Provisioning-Signature").c_str();
    const std::string nonce = server_.header("X-Provisioning-Nonce").c_str();
    if (nonce.size() != 32 || nonce.find_first_not_of("0123456789abcdef") != std::string::npos) { error(400, ErrorCodes::INVALID_REQUEST, "Invalid nonce"); return; }
    std::string raw, message;
    if (write) {
        // Keep headroom for Wi-Fi, LittleFS, HMAC and allocator overhead. Only
        // one JSON workspace and two body-sized strings coexist at peak.
        const auto& body = server_.arg("plain");
        const size_t bodySize = body.length();
        if (bodySize > Config::MAX_PROVISIONING_BODY_BYTES) {
            error(413, ErrorCodes::BODY_TOO_LARGE, "Body exceeds configured limit"); return;
        }
        const size_t workspace = ConfigurationManager::workspaceBytes(bodySize);
        if (ESP.getFreeHeap() < 8192 + workspace + 2 * bodySize) {
            error(503, ErrorCodes::INTERNAL_ERROR, "Insufficient memory for provisioning"); return;
        }
        String type = server_.header("Content-Type"); type.toLowerCase();
        if (type != "application/json" || server_.hasHeader("Transfer-Encoding")) { error(415, ErrorCodes::INVALID_REQUEST, "Use JSON"); return; }
        raw.assign(body.c_str(), bodySize);
        DynamicJsonDocument envelope(workspace);
        if (!envelope.capacity()) { error(503, ErrorCodes::INTERNAL_ERROR, "Insufficient memory for provisioning"); return; }
        if (!ConfigurationManager::decode(raw, envelope)) { error(400, ErrorCodes::INVALID_REQUEST, "Invalid configuration envelope"); return; }
        message = ConfigurationManager::requestMessage(envelope.as<JsonVariantConst>(), nonce);
    } else {
        message = std::string("GET\n") + RuntimeSettings::get().deviceCode.c_str() + "\n" + nonce;
    }
    if (!ProvisionCrypto::equal(signature, ProvisionCrypto::sign(key, message))) { error(401, ErrorCodes::UNAUTHORIZED, "Invalid provisioning signature"); return; }
    message.clear(); message.shrink_to_fit();
    const auto result = write ? configuration_->apply(raw) : configuration_->current();
    const std::string response = std::string("RESPONSE\n") + (write ? signature : nonce) + "\n" + std::to_string(result.id) + "\n" +
        std::to_string(result.version) + "\n" + result.hash + "\n" + result.status + "\n" + result.error;
    doc_.clear(); doc_["success"] = true; doc_["configurationId"] = result.id; doc_["version"] = result.version;
    doc_["payloadHash"] = result.hash.c_str(); doc_["status"] = result.status.c_str(); doc_["errorCode"] = result.error.c_str();
    const auto signedResponse = ProvisionCrypto::sign(key, response); doc_["signature"] = signedResponse.c_str(); send();
}
void ApiServer::drivers() {
    // Metadata is built on demand; do not enlarge every existing response buffer.
    DynamicJsonDocument manifest(DriverManifest::CAPACITY);
    if (!DriverManifest::build(manifest, drivers_)) {
        error(500, ErrorCodes::INTERNAL_ERROR, "Driver manifest capacity exceeded"); return;
    }
    String output;
    if (!output.reserve(measureJson(manifest))) {
        error(503, ErrorCodes::INTERNAL_ERROR, "Insufficient memory for driver manifest"); return;
    }
    serializeJson(manifest, output);
    server_.sendHeader("Cache-Control", "no-store");
    server_.send(200, "application/json", output);
}
bool ApiServer::authenticate() {
    bool valid = true;
    if (Config::REQUIRE_DEVICE_AUTH) valid = strlen(RuntimeSettings::get().deviceSecret.c_str()) &&
        server_.header("X-Device-Code") == RuntimeSettings::get().deviceCode.c_str() && server_.header("X-Device-Token") == RuntimeSettings::get().deviceSecret.c_str();
    if (Config::REQUIRE_GATEWAY_AUTH) valid = valid && strlen(Secrets::GATEWAY_TOKEN) &&
        server_.header("X-Gateway-Code") == Config::GATEWAY_CODE && server_.header("X-Gateway-Token") == Secrets::GATEWAY_TOKEN;
    if (!valid) error(401,ErrorCodes::UNAUTHORIZED,"Valid node credentials required");
    return valid;
}
bool ApiServer::body() {
    const String body = server_.arg("plain");
    if (body.length() > Config::MAX_API_BODY_BYTES) { error(413,ErrorCodes::BODY_TOO_LARGE,"Body exceeds configured limit"); return false; }
    String contentType = server_.header("Content-Type"); contentType.toLowerCase();
    const int separator = contentType.indexOf(';'); if (separator >= 0) contentType = contentType.substring(0,separator);
    contentType.trim();
    if (contentType != "application/json" || server_.hasHeader("Transfer-Encoding")) { error(415,ErrorCodes::INVALID_REQUEST,"Use application/json and Content-Length"); return false; }
    if (!JsonSafety::parse(body.c_str(),body.length(),doc_)) { error(400,ErrorCodes::INVALID_JSON,"Invalid JSON object"); return false; }
    return true;
}
void ApiServer::send(int status) {
    if (doc_.overflowed() || measureJson(doc_) >= sizeof(output_)) {
        server_.send(500,"application/json","{\"success\":false,\"errorCode\":\"INTERNAL_ERROR\",\"message\":\"JSON capacity exceeded\"}"); return;
    }
    serializeJson(doc_,output_,sizeof(output_));
    server_.sendHeader("Cache-Control","no-store"); server_.send(status,"application/json",output_);
}
void ApiServer::error(int status, const char* code, const char* message) {
    doc_.clear(); doc_["success"] = false; doc_["errorCode"] = code; doc_["message"] = message; send(status);
}
void ApiServer::info() {
    Logger::log("API","GET /api/node/info");
    if (!queue_.healthy()) { error(503,ErrorCodes::STORAGE_ERROR,"Queue requires recovery"); return; }
    doc_.clear(); doc_["success"] = true; doc_["deviceCode"] = RuntimeSettings::get().deviceCode.c_str();
    doc_["nodeId"] = RuntimeSettings::get().nodeId; doc_["farmId"] = RuntimeSettings::get().farmId; doc_["zoneId"] = RuntimeSettings::get().zoneId;
    doc_["firmwareVersion"] = Config::FIRMWARE_VERSION; doc_["deviceType"] = Config::DEVICE_TYPE;
    doc_["installationSampleVersion"] = 1;
    doc_["sequenceCursor"] = queue_.sequenceCursor();
    doc_["pendingRecords"] = queue_.pendingCount(); send();
}
void ApiServer::data() {
    Logger::log("API","GET /api/node/data");
    size_t limit = Config::MAX_API_BATCH_SIZE;
    if (server_.hasArg("limit") && !JsonSafety::limit(server_.arg("limit").c_str(),limit)) { error(400,ErrorCodes::INVALID_LIMIT,"limit must be a positive integer"); return; }
    if (!queue_.healthy()) { error(503,ErrorCodes::STORAGE_ERROR,"Queue requires recovery"); return; }
    const bool filtered = server_.hasArg("afterSequence");
    size_t cursor = 0;
    if (filtered && !HttpBounds::contentLength(server_.arg("afterSequence").c_str(), UINT32_MAX, cursor)) {
        error(400,ErrorCodes::INVALID_REQUEST,"afterSequence must be an unsigned 32-bit integer"); return;
    }
    const size_t first = filtered ? queue_.firstAfter(cursor) : 0;
    const size_t count = std::min(limit, queue_.pendingCount() - first);
    doc_.clear(); doc_["success"] = true; doc_["deviceCode"] = RuntimeSettings::get().deviceCode.c_str(); doc_["count"] = count;
    if (filtered) doc_["afterSequence"] = cursor;
    serializeJson(doc_,output_,sizeof(output_));
    String prefix(output_); prefix.remove(prefix.length() - 1); prefix += ",\"records\":[";
    size_t length = prefix.length() + 2 + (count ? count - 1 : 0);
    for (size_t i = 0; i < count; ++i) {
        Measurement record;
        if (!queue_.readAt(first + i,record)) { error(503,ErrorCodes::STORAGE_ERROR,"Record read failed"); return; }
        doc_.clear(); MeasurementCodec::toJson(record,doc_.to<JsonObject>());
        if (doc_.overflowed() || measureJson(doc_) >= sizeof(output_)) { error(500,ErrorCodes::INTERNAL_ERROR,"Record exceeds buffer"); return; }
        length += measureJson(doc_);
    }
    // Known Content-Length works with ESP32's bounded HTTP/1.0 client; no giant document.
    server_.setContentLength(length); server_.sendHeader("Cache-Control","no-store");
    server_.send(200,"application/json",""); server_.sendContent(prefix);
    for (size_t i = 0; i < count; ++i) {
        Measurement record;
        if (!queue_.readAt(first + i,record)) { server_.client().stop(); return; }
        doc_.clear(); MeasurementCodec::toJson(record,doc_.to<JsonObject>());
        serializeJson(doc_,output_,sizeof(output_));
        if (i) server_.sendContent(",");
        server_.sendContent(output_);
        yield();
    }
    server_.sendContent("]}");
}
void ApiServer::ack() {
    Logger::log("API","POST /api/node/ack");
    if (!JsonSafety::ackIds(doc_["recordIds"])) { error(400,ErrorCodes::INVALID_REQUEST,"recordIds must contain 1..10 bounded strings"); return; }
    // Validate the entire array before changing any state.
    size_t acked = 0;
    for (JsonVariantConst id : doc_["recordIds"].as<JsonArrayConst>()) {
        const AckResult result = queue_.acknowledge(id.as<const char*>());
        if (result == AckResult::Error) { error(503,ErrorCodes::STORAGE_ERROR,"ACK not fully committed; safe to retry exact IDs"); return; }
        if (result == AckResult::Acked) { ++acked; Serial.printf("[ACK] Marked %s ACKED\n",id.as<const char*>()); }
    }
    doc_.clear(); doc_["success"] = true; doc_["ackedCount"] = acked; send();
}
void ApiServer::health() {
    Logger::log("API","GET /api/node/health");
    doc_.clear(); doc_["success"] = true; doc_["deviceCode"] = RuntimeSettings::get().deviceCode.c_str();
    doc_["status"] = !queue_.healthy() ? "STORAGE_ERROR" : queue_.full() ? "STORAGE_FULL" : "OK";
    doc_["uptimeMs"] = millis(); doc_["freeHeap"] = ESP.getFreeHeap();
    doc_["gatewayConnected"] = WiFi.status() == WL_CONNECTED;
    if (WiFi.status() == WL_CONNECTED) doc_["wifiRSSI"] = WiFi.RSSI(); else doc_["wifiRSSI"] = nullptr;
    if (queue_.healthy()) doc_["pendingRecords"] = queue_.pendingCount(); else doc_["pendingRecords"] = nullptr;
    doc_["storageHealthy"] = queue_.healthy(); doc_["storageFull"] = queue_.full();
    doc_["timeSynced"] = time_.synced(); doc_["demoMode"] = bool(DEMO_MODE); send();
}
void ApiServer::setTime() {
    Logger::log("API","POST /api/node/time");
    if (!JsonSafety::unixTime(doc_["unixTime"]) || !time_.synchronize(doc_["unixTime"].as<uint64_t>(),millis())) { error(400,ErrorCodes::TIME_INVALID,"Unix seconds must be between 2020 and 2100"); return; }
    Logger::log("TIME","Gateway time synchronized");
    doc_.clear(); doc_["success"] = true; doc_["timeSynced"] = true; send();
}

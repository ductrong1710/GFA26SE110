#include "setup/SetupPortal.h"
#include "setup/SetupPage.h"
#include "protocol/JsonSafety.h"
#include <ESP8266WiFi.h>
extern "C" {
#include <user_interface.h>
}

namespace {
bool equal(const std::string& a, const std::string& b) {
    if (a.size() != b.size()) return false;
    unsigned char difference = 0;
    for (size_t i = 0; i < a.size(); ++i) difference |= a[i] ^ b[i];
    return difference == 0;
}
bool text(JsonVariantConst value, std::string& target) {
    if (!value.is<const char*>()) return false;
    const JsonString input = value.as<JsonString>();
    if (input.size() != strlen(input.c_str())) return false;
    target.assign(input.c_str(), input.size());
    return true;
}
}

bool SetupPortal::parseBody(const String& raw, JsonDocument& doc) {
    if (!raw.length() || raw.length() > Config::MAX_SETUP_BODY_BYTES) return false;
    JsonSafety::Reader reader{raw.c_str(), raw.length(), 0};
    if (deserializeJson(doc, reader, DeserializationOption::NestingLimit(2)) || !doc.is<JsonObject>() || doc.overflowed()) return false;
    for (int ch = reader.read(); ch >= 0; ch = reader.read()) if (!isspace(static_cast<unsigned char>(ch))) return false;
    return true;
}

bool SetupPortal::begin() {
    if (active_) return true;
    if (settings_.state() != DeviceSettingsState::Missing && settings_.state() != DeviceSettingsState::Ready) return false;
    unsigned char bytes[16];
    if (os_get_random(bytes, sizeof(bytes)) != 0) return false;
    const char alphabet[] = "0123456789abcdef";
    token_.clear();
    for (unsigned char byte : bytes) { token_ += alphabet[byte >> 4]; token_ += alphabet[byte & 15]; }
    WiFi.persistent(false);
    WiFi.mode(WIFI_AP);
    const IPAddress address(192, 168, 4, 1);
    char ssid[32];
    snprintf(ssid, sizeof(ssid), "SmartFarm-Setup-%06X", static_cast<unsigned>(ESP.getChipId()));
    // Open Wi-Fi is an explicit product requirement. Do not add a shared default key.
    if (!WiFi.softAPConfig(address, address, IPAddress(255, 255, 255, 0)) || !WiFi.softAP(ssid)) {
        WiFi.softAPdisconnect(true); token_.clear(); return false;
    }
    if (!routesReady_) {
        server_.collectHeaders("Host", "Origin", "Content-Type", "Transfer-Encoding", "X-Setup-Token");
        server_.on("/", HTTP_GET, [this]() { if (allowed()) { headers(); server_.send_P(200, "text/html; charset=utf-8", SETUP_PAGE); } });
        server_.on("/api/setup/settings", HTTP_GET, [this]() { if (allowed()) read(); });
        server_.on("/api/setup/settings", HTTP_POST, [this]() { if (allowed()) save(); });
        server_.on("/api/setup/preview", HTTP_POST, [this]() { if (allowed()) save(true); });
        server_.onNotFound([this]() { error(404, "NOT_FOUND"); });
        routesReady_ = true;
    }
    openedAt_ = millis(); nextAttemptAt_ = openedAt_; active_ = true; saved_ = false;
    server_.begin();
    return true;
}
void SetupPortal::loop() {
    if (!active_) return;
    if (static_cast<uint32_t>(millis() - openedAt_) >= LIFETIME_MS) { stop(); return; }
    server_.handleClient();
}
void SetupPortal::stop() {
    server_.stop(); WiFi.softAPdisconnect(true); active_ = false; token_.clear();
}
void SetupPortal::headers() {
    server_.sendHeader("Cache-Control", "no-store");
    server_.sendHeader("X-Frame-Options", "DENY");
    server_.sendHeader("X-Content-Type-Options", "nosniff");
    server_.sendHeader("Referrer-Policy", "no-referrer");
    server_.sendHeader("Content-Security-Policy", "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'");
}
void SetupPortal::error(int status, const char* code) {
    headers();
    const std::string body = std::string("{\"success\":false,\"errorCode\":\"") + code + "\"}";
    server_.send(status, "application/json", body.c_str());
}
bool SetupPortal::allowed() {
    const String host = server_.header("Host");
    if (!active_ || saved_ || static_cast<uint32_t>(millis() - openedAt_) >= LIFETIME_MS ||
        server_.client().localIP() != WiFi.softAPIP() || (host != "192.168.4.1" && host != "192.168.4.1:80")) {
        error(403, "SETUP_UNAVAILABLE"); return false;
    }
    // Reject cross-origin reads too; no CORS permission is ever emitted.
    const String origin = server_.header("Origin");
    if (origin.length() && origin != "http://192.168.4.1" && origin != "http://192.168.4.1:80") {
        error(403, "INVALID_ORIGIN"); return false;
    }
    return true;
}
void SetupPortal::read() {
    DynamicJsonDocument doc(1536);
    const auto& value = settings_.get();
    doc["configured"] = settings_.state() == DeviceSettingsState::Ready;
    doc["deviceCode"] = value.deviceCode; doc["nodeId"] = value.nodeId;
    doc["farmId"] = value.farmId; doc["zoneId"] = value.zoneId;
    doc["gatewaySsid"] = value.gatewaySsid; doc["gatewayBaseUrl"] = value.gatewayBaseUrl;
    doc["csrfToken"] = token_;
    String response; serializeJson(doc, response); headers(); server_.send(200, "application/json", response);
}
bool SetupPortal::readFields(JsonDocument& doc, DeviceSettingsData& value) {
    if (!text(doc["deviceCode"], value.deviceCode) || !text(doc["gatewaySsid"], value.gatewaySsid) ||
        !text(doc["gatewayBaseUrl"], value.gatewayBaseUrl) || !text(doc["gatewayPassword"], value.gatewayPassword) ||
        !text(doc["deviceSecret"], value.deviceSecret) || !text(doc["provisioningSecret"], value.provisioningSecret) ||
        !doc["nodeId"].is<int>() || !doc["farmId"].is<int>() || !doc["zoneId"].is<int>()) {
        return false;
    }
    value.nodeId = doc["nodeId"]; value.farmId = doc["farmId"]; value.zoneId = doc["zoneId"];
    return true;
}
void SetupPortal::save(bool preview) {
    const String origin = server_.header("Origin");
    if ((origin != "http://192.168.4.1" && origin != "http://192.168.4.1:80") || !equal(server_.header("X-Setup-Token").c_str(), token_)) { error(403, "INVALID_SETUP_TOKEN"); return; }
    // One authorization attempt each second; no delay blocking acquisition or timeout handling.
    if (static_cast<int32_t>(millis() - nextAttemptAt_) < 0) { error(429, "RETRY_LATER"); return; }
    nextAttemptAt_ = millis() + 1000;
    const String raw = server_.arg("plain");
    if (raw.length() > Config::MAX_SETUP_BODY_BYTES) { error(413, "BODY_TOO_LARGE"); return; }
    if (server_.header("Content-Type") != "application/json" || server_.hasHeader("Transfer-Encoding")) { error(415, "USE_JSON"); return; }
    if (ESP.getFreeHeap() < 16000 + 3 * raw.length()) { error(503, "LOW_MEMORY"); return; }
    DynamicJsonDocument doc(3072);
    if (!parseBody(raw, doc)) { error(400, "INVALID_JSON"); return; }
    const bool configured = settings_.state() == DeviceSettingsState::Ready;
    std::string currentSecret;
    if (configured && (!text(doc["currentDeviceSecret"], currentSecret) || !equal(currentSecret, settings_.get().deviceSecret))) {
        error(401, "CURRENT_DEVICE_SECRET_REQUIRED"); return;
    }
    DeviceSettingsData value;
    if ((preview || doc.containsKey("schemaVersion")) && (!doc["schemaVersion"].is<int>() || doc["schemaVersion"].as<int>() != 1)) {
        error(400, "UNSUPPORTED_SCHEMA_VERSION"); return;
    }
    if (!readFields(doc, value)) { error(400, "INVALID_FIELDS"); return; }
    if (configured) {
        const auto& prior = settings_.get();
        if (value.deviceCode != prior.deviceCode || value.nodeId != prior.nodeId ||
            value.farmId != prior.farmId || value.zoneId != prior.zoneId) { error(400, "IDENTITY_LOCKED"); return; }
        if (value.gatewayPassword.empty()) value.gatewayPassword = prior.gatewayPassword;
        if (value.deviceSecret.empty()) value.deviceSecret = prior.deviceSecret;
        if (value.provisioningSecret.empty()) value.provisioningSecret = prior.provisioningSecret;
    }
    if (const char* invalid = DeviceSettings::validate(value)) { error(400, invalid); return; }
    if (preview) {
        headers(); server_.send(200, "application/json", "{\"success\":true}"); return;
    }
    const char* failure = settings_.save(value);
    if (failure) { error(400, failure); return; }
    headers(); server_.send(200, "application/json", "{\"success\":true,\"message\":\"Saved. Device restarting; setup Wi-Fi will close.\"}");
    saved_ = true; // NodeApp allows response transmission, stops AP and reboots into STA.
}

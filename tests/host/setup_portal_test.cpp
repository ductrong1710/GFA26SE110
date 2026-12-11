#include "setup/SetupPortal.h"
#include "Config.h"
#include "MemoryStore.h"
#include <ESP8266WiFi.h>
#include <ArduinoJson.h>
#include <cassert>
#include <iostream>

namespace {
const char* route = "/api/setup/settings";
std::string body(const char* current = "", bool blank = false, const char* code = "SENSOR-LOCAL") {
    DynamicJsonDocument doc(2048);
    doc["deviceCode"] = code; doc["nodeId"] = 1; doc["farmId"] = 2; doc["zoneId"] = 3;
    doc["gatewaySsid"] = "Field gateway"; doc["gatewayBaseUrl"] = "http://192.168.4.1";
    doc["gatewayPassword"] = blank ? "" : "gateway-test-password";
    doc["deviceSecret"] = blank ? "" : "collection-test-secret";
    doc["provisioningSecret"] = blank ? "" : "independent-provisioning-test-secret-123";
    doc["currentDeviceSecret"] = current;
    std::string raw; serializeJson(doc, raw); return raw;
}
void setupHeaders(ESP8266WebServer& server) {
    server.headers.clear(); server.args.clear();
    server.headers["Host"] = "192.168.4.1";
    server.headers["Origin"] = "http://192.168.4.1";
    server.headers["Content-Type"] = "application/json";
    ESP8266WebServer::clientLocalAddress = IPAddress(192,168,4,1);
}
std::string token(ESP8266WebServer& server) {
    server.request(route);
    assert(server.status == 200);
    DynamicJsonDocument doc(1536);
    assert(!deserializeJson(doc, server.response));
    assert(!doc.containsKey("deviceSecret") && !doc.containsKey("provisioningSecret") && !doc.containsKey("gatewayPassword"));
    return doc["csrfToken"].as<const char*>();
}
void post(ESP8266WebServer& server, const std::string& raw, int expected) {
    HardwareStub::now += 1000;
    server.args["plain"] = raw;
    server.request(route, HTTP_POST);
    assert(server.status == expected);
}
}
int main() {
    MemoryStore store;
    DeviceSettings settings(store);
    assert(settings.begin() == DeviceSettingsState::Missing);
    SetupPortal portal(settings);
    assert(portal.begin() && portal.active() && !portal.saved());
    assert(WiFi.apEnabled && WiFi.apPassword.empty() && WiFi.apSsid == "SmartFarm-Setup-ABC123" && WiFi.currentMode == WIFI_AP);
    auto& server = *ESP8266WebServer::instance;
    setupHeaders(server);
    server.request("/"); assert(server.status == 200);
    assert(server.response.find("<form") != std::string::npos);
    assert(server.response.find("innerHTML") == std::string::npos);
    assert(server.responseHeaders["Cache-Control"] == "no-store" && server.responseHeaders["X-Frame-Options"] == "DENY");
    const auto firstToken = token(server); assert(firstToken.size() == 32);
    post(server, body(), 403); assert(store.files.empty());
    server.headers["X-Setup-Token"] = firstToken;
    server.headers["Host"] = "attacker.example"; post(server, body(), 403);
    server.headers["Host"] = "192.168.4.1";
    server.headers["Origin"] = "http://attacker.example"; post(server, body(), 403);
    server.headers.erase("Origin"); post(server, body(), 403);
    server.headers["Origin"] = ""; post(server, body(), 403);
    server.headers["Origin"] = "http://192.168.4.1";
    ESP8266WebServer::clientLocalAddress = IPAddress(192,168,1,9); post(server, body(), 403);
    ESP8266WebServer::clientLocalAddress = IPAddress(192,168,4,1);
    post(server, std::string(Config::MAX_SETUP_BODY_BYTES + 1, 'x'), 413);
    post(server, body() + "garbage", 400);
    server.headers["Content-Type"] = "text/plain"; post(server, body(), 415);
    server.headers["Content-Type"] = "application/json";
    server.headers["Transfer-Encoding"] = "chunked"; post(server, body(), 415);
    server.headers.erase("Transfer-Encoding");
    ESP.freeHeap = 1000; post(server, body(), 503); ESP.freeHeap = 40000;
    assert(store.files.empty());
    // Quick Setup preview uses the same validation but never persists or reboots.
    HardwareStub::now += 1000;
    auto quick = body(); quick.insert(1, "\"schemaVersion\":1,");
    server.args["plain"] = quick; server.request("/api/setup/preview", HTTP_POST);
    assert(server.status == 200 && store.files.empty() && !portal.saved());
    assert(server.response.find("collection-test-secret") == std::string::npos);
    HardwareStub::now += 1000;
    server.args["plain"] = body(); server.request("/api/setup/preview", HTTP_POST);
    assert(server.status == 400 && store.files.empty());
    HardwareStub::now += 1000;
    quick.replace(quick.find("schemaVersion\":1") + 15, 1, "2");
    server.args["plain"] = quick; server.request("/api/setup/preview", HTTP_POST);
    assert(server.status == 400 && store.files.empty());
    store.failWrite = true; post(server, body(), 400); assert(!portal.saved()); store.failWrite = false;
    post(server, body(), 200); assert(portal.saved());
    assert(server.response.find("collection-test-secret") == std::string::npos);
    const auto persisted = store.files;
    post(server, body(), 403); assert(store.files == persisted);
    portal.stop(); assert(!portal.active() && !WiFi.apEnabled);

    // A new physical setup session cannot reuse a stale token or reveal stored credentials.
    assert(portal.begin()); setupHeaders(server);
    const auto secondToken = token(server); assert(secondToken != firstToken);
    assert(server.response.find("collection-test-secret") == std::string::npos);
    assert(server.response.find("gateway-test-password") == std::string::npos);
    server.headers["X-Setup-Token"] = firstToken; post(server, body(), 403);
    server.headers["X-Setup-Token"] = secondToken;
    for (const auto& item : {std::make_pair(body(), 401), std::make_pair(body("collection-test-secret", true, "OTHER-NODE"), 400),
                              std::make_pair(body("collection-test-secret", true), 200)}) {
        HardwareStub::now += 1000;
        auto raw = item.first; raw.insert(1, "\"schemaVersion\":1,");
        server.args["plain"] = raw; server.request("/api/setup/preview", HTTP_POST);
        assert(server.status == item.second && store.files == persisted && !portal.saved());
    }
    post(server, body(), 401); assert(store.files == persisted);
    post(server, body("wrong"), 401); assert(store.files == persisted);
    post(server, body("collection-test-secret", true, "OTHER-NODE"), 400); assert(store.files == persisted);
    post(server, body("collection-test-secret", true), 200);
    assert(settings.get().deviceSecret == "collection-test-secret");
    assert(settings.get().gatewayPassword == "gateway-test-password");
    assert(settings.get().provisioningSecret == "independent-provisioning-test-secret-123");
    portal.stop(); assert(portal.begin()); setupHeaders(server);
    HardwareStub::now += SetupPortal::LIFETIME_MS;
    server.request(route); assert(server.status == 403);
    portal.loop(); assert(!portal.active() && !WiFi.apEnabled);

    // Wrap-safe deadline and one attempt per second; old sessions are never prolonged by requests.
    HardwareStub::now = 0xfffffff0U;
    assert(portal.begin()); setupHeaders(server);
    server.headers["X-Setup-Token"] = token(server);
    server.args["plain"] = body(); server.request(route, HTTP_POST); assert(server.status == 401);
    server.request(route, HTTP_POST); assert(server.status == 429);
    HardwareStub::now += SetupPortal::LIFETIME_MS; portal.loop(); assert(!portal.active());

    // Maximum-length settings plus current authorization and JSON escaping fit the setup-only bound.
    MemoryStore maximumStore; DeviceSettings maximum(maximumStore);
    assert(maximum.begin() == DeviceSettingsState::Missing);
    DeviceSettingsData large;
    large.deviceCode = std::string(64, 'N'); large.nodeId = 2147483647; large.farmId = 2147483647; large.zoneId = 2147483647;
    large.gatewaySsid = "\"</script><img src=x>"; large.gatewaySsid.resize(32, ' ');
    large.gatewayBaseUrl = "http://gateway/"; large.gatewayBaseUrl.resize(192, 'a');
    large.gatewayPassword = std::string(63, 'w'); large.deviceSecret = std::string(128, '"');
    large.provisioningSecret = std::string(128, '\\');
    assert(!maximum.save(large));
    SetupPortal maximumPortal(maximum); assert(maximumPortal.begin());
    auto& maximumServer = *ESP8266WebServer::instance; setupHeaders(maximumServer);
    maximumServer.headers["X-Setup-Token"] = token(maximumServer);
    DynamicJsonDocument response(2048); assert(!deserializeJson(response, maximumServer.response));
    assert(response["gatewaySsid"].as<std::string>() == large.gatewaySsid);
    DynamicJsonDocument request(4096);
    request["deviceCode"] = large.deviceCode; request["nodeId"] = large.nodeId; request["farmId"] = large.farmId; request["zoneId"] = large.zoneId;
    request["gatewaySsid"] = large.gatewaySsid; request["gatewayBaseUrl"] = large.gatewayBaseUrl;
    request["gatewayPassword"] = large.gatewayPassword; request["deviceSecret"] = large.deviceSecret;
    request["provisioningSecret"] = large.provisioningSecret; request["currentDeviceSecret"] = large.deviceSecret;
    std::string maximumRaw; serializeJson(request, maximumRaw);
    assert(maximumRaw.size() > Config::MAX_API_BODY_BYTES && maximumRaw.size() <= Config::MAX_SETUP_BODY_BYTES);
    post(maximumServer, maximumRaw, 200); assert(maximumPortal.saved()); maximumPortal.stop();
    MemoryStore legacy; legacy.files["/identity"] = "prior";
    DeviceSettings locked(legacy); assert(locked.begin() == DeviceSettingsState::LegacyLocked);
    SetupPortal unavailable(locked); assert(!unavailable.begin());
    std::cout << "Setup portal bounds, authorization, redaction and lifecycle passed\n";
}

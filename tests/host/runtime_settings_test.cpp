#include <cassert>
#include <cstdio>
#include "MemoryStore.h"
#include "settings/RuntimeSettings.h"
#include "network/ApiServer.h"
#include "protocol/GatewayProtocol.h"
#include "protocol/MeasurementCodec.h"
#include "provisioning/Crypto.h"

int main() {
    auto settings = RuntimeSettings::get();
    settings.deviceCode = "FIELD-042";
    settings.nodeId = 42; settings.farmId = 7; settings.zoneId = 9;
    settings.deviceSecret = "runtime-collection-token";
    settings.provisioningSecret = "runtime-provisioning-key-01234567890123456789";
    RuntimeSettings::activate(settings);
    MemoryStore store; MeasurementQueue queue(store); assert(queue.begin());
    Measurement reading; reading.reading.temperature = 25;
    assert(queue.append(reading) == SaveResult::Saved);
    assert(store.files.at("/pending/0000000001.rec").find("FIELD-042-1") != std::string::npos);
    assert(queue.acknowledge("SENSOR-001-1") == AckResult::NotPending);
    DynamicJsonDocument doc(8192);
    GatewayProtocol::registration(doc, "192.168.4.2", 0xAB12);
    assert(MeasurementCodec::textEquals(doc["chipId"],"00AB12"));
    assert(doc["deviceCode"] == "FIELD-042" && doc["farmId"] == 7 && doc["zoneId"] == 9);
    doc.clear(); doc["success"] = true; doc["authenticated"] = true; doc["deviceCode"] = "SENSOR-001";
    assert(!GatewayProtocol::registered(doc)); doc["deviceCode"] = "FIELD-042"; assert(GatewayProtocol::registered(doc));
    DriverRegistry drivers; ConfigurationManager config(store, drivers); assert(config.begin());
    TimeManager time; ApiServer api(queue, time, drivers, &config); api.begin();
    auto& http = *ESP8266WebServer::instance;
    http.headers["X-Device-Code"] = "SENSOR-001"; http.headers["X-Device-Token"] = settings.deviceSecret;
    http.request("/api/node/info"); assert(http.status == 401);
    http.headers["X-Device-Code"] = settings.deviceCode;
    http.request("/api/node/info"); assert(http.status == 200);
    assert(!deserializeJson(doc, http.response.c_str()));
    assert(doc["nodeId"] == 42 && doc["farmId"] == 7 && doc["zoneId"] == 9);
    const std::string nonce(32, 'a');
    http.headers["X-Provisioning-Nonce"] = nonce;
    http.headers["X-Provisioning-Signature"] = ProvisionCrypto::sign(settings.provisioningSecret, "GET\nFIELD-042\n" + nonce);
    http.request("/api/node/config"); assert(http.status == 200);
    assert(!deserializeJson(doc, http.response.c_str()));
    assert(ProvisionCrypto::equal(doc["signature"].as<const char*>(),
        ProvisionCrypto::sign(settings.provisioningSecret, "RESPONSE\n" + nonce + "\n0\n0\n\nNONE\n")));
    const std::string payload = R"({"schemaVersion":1,"measurementSchemaVersion":2,"farmId":7,"zoneId":9,"sensorNodeId":42,"sensorNodeCode":"FIELD-042","sensorGatewayId":1,"boardType":"ESP8266","firmwareVersion":"1.3.0","sensors":[{"driverCode":"DHT11","driverVersion":"1.0.0","samplingIntervalMs":10000,"serial":"DHT-RUNTIME","configuration":{"enabled":true,"pin":4},"pins":{"data":"4"},"channels":{"TEMPERATURE":"canopy","HUMIDITY":"humidity"}}]})";
    doc.clear(); doc["schemaVersion"] = 1; doc["configurationId"] = 1; doc["version"] = 1;
    doc["payloadHash"] = ProvisionCrypto::hash(payload); doc["payloadJson"] = payload;
    std::string envelope; serializeJson(doc, envelope);
    const auto message = ConfigurationManager::requestMessage(doc.as<JsonVariantConst>(), nonce);
    assert(message.find("PUT\nFIELD-042\n") == 0);
    http.headers["Content-Type"] = "application/json"; http.args["plain"] = envelope;
    http.headers["X-Provisioning-Signature"] = ProvisionCrypto::sign(settings.provisioningSecret, message);
    http.request("/api/node/config", HTTP_PUT); assert(http.status == 200);
    assert(config.current().status == "APPLIED");
    assert(config.sample(reading) && reading.schemaVersion == 2);
    assert(queue.append(reading) == SaveResult::Saved);
    assert(store.files.at("/pending/0000000002.rec").size() <= 64);
    assert(queue.readAt(1, reading));
    doc.clear(); MeasurementCodec::toJson(reading, doc.to<JsonObject>());
    assert(doc["recordId"] == "FIELD-042-2" && doc["deviceCode"] == "FIELD-042");
    const auto frozen = store.files;
    settings.gatewaySsid = "replacement-gateway"; settings.deviceSecret = "rotated-runtime-token";
    RuntimeSettings::activate(settings);
    MeasurementQueue restart(store); assert(restart.begin() && restart.pendingCount() == 2);
    assert(store.files == frozen);
    http.request("/api/node/info"); assert(http.status == 401);
    http.headers["X-Device-Token"] = settings.deviceSecret;
    http.request("/api/node/info"); assert(http.status == 200);
    assert(restart.acknowledge("FIELD-042-1") == AckResult::Acked);
    RuntimeSettings::activate(DeviceSettingsData{});
    MemoryStore empty; MeasurementQueue unconfigured(empty);
    assert(!unconfigured.begin() && empty.files.empty());
    puts("runtime_settings_test: runtime identity, registration, auth, signed v2 provisioning, credential rotation and fail-closed queue passed");
}

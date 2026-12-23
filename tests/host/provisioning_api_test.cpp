#include "network/ApiServer.h"
#include "storage/DeploymentStore.h"
#include "settings/RuntimeSettings.h"
#include "provisioning/Crypto.h"
#include "MemoryStore.h"
#include "Credentials.h"
#include "ProvisioningSecret.h"
#include <DHT.h>
#include <ESP8266WiFi.h>
#include <cassert>
#include <cstdio>
#include <stdexcept>
#include <iostream>

namespace {
struct FaultStore : MemoryStore {
    std::string failedWrite, failedRead, corruptRead, crashAfterWrite;
    int writes = 0;
    bool writeAtomic(const char* path, const char* data, size_t length) override {
        ++writes;
        if (failedWrite == path) return false;
        const bool ok = MemoryStore::writeAtomic(path, data, length);
        if (crashAfterWrite == path) throw std::runtime_error("power loss");
        return ok;
    }
    ReadResult read(const char* path, char* out, size_t capacity, size_t& length) override {
        if (failedRead == path) return ReadResult::Error;
        const auto result = MemoryStore::read(path, out, capacity, length);
        if (corruptRead == path && length) out[length - 1] ^= 1;
        return result;
    }
};

std::string payload(int pin = 5, int interval = 12000) {
    DynamicJsonDocument doc(8192);
    doc["schemaVersion"] = 1; doc["farmId"] = Config::FARM_ID; doc["zoneId"] = Config::ZONE_ID;
    doc["sensorNodeId"] = Config::NODE_ID; doc["sensorNodeCode"] = Config::DEVICE_CODE;
    doc["sensorGatewayId"] = 1; doc["sensorGatewayCode"] = "ESP32-001";
    doc["boardType"] = "ESP8266"; doc["firmwareVersion"] = Config::FIRMWARE_VERSION;
    doc["manifestHash"] = std::string(64, 'a');
    auto sensors = doc.createNestedArray("sensors");
    auto dht = sensors.createNestedObject();
    dht["serialId"] = 10; dht["setupId"] = 20; dht["serial"] = "DHT-001";
    dht["driverId"] = 1; dht["driverCode"] = "DHT11"; dht["driverVersion"] = "1.0.0";
    dht["samplingIntervalMs"] = interval;
    dht.createNestedObject("pins")["data"] = std::to_string(pin);
    auto channels = dht.createNestedObject("channels");
    channels["TEMPERATURE"] = "temperature"; channels["HUMIDITY"] = "humidity";
    auto config = dht.createNestedObject("configuration");
    config["enabled"] = true; config["pin"] = pin;
    auto soil = sensors.createNestedObject();
    soil["serialId"] = 11; soil["setupId"] = 20; soil["serial"] = "SOIL-001";
    soil["driverId"] = 2; soil["driverCode"] = "SOIL_MOISTURE"; soil["driverVersion"] = "1.0.0";
    soil["samplingIntervalMs"] = interval;
    soil.createNestedObject("pins")["adc"] = "A0";
    soil.createNestedObject("channels")["SOIL_MOISTURE"] = "soilMoisture";
    config = soil.createNestedObject("configuration");
    config["enabled"] = true; config["pin"] = "A0"; config["dryAdc"] = 900;
    config["wetAdc"] = 300; config["disconnectedLow"] = 2; config["disconnectedHigh"] = 1021;
    std::string output; serializeJson(doc, output); return output;
}
std::string envelope(int id, int version, const std::string& raw, const std::string& hash = "") {
    DynamicJsonDocument doc(8192);
    doc["schemaVersion"] = 1; doc["configurationId"] = id; doc["version"] = version;
    doc["payloadHash"] = hash.empty() ? ProvisionCrypto::hash(raw) : hash; doc["payloadJson"] = raw;
    std::string output; serializeJson(doc, output); return output;
}
std::string signature(const std::string& raw) {
    DynamicJsonDocument doc(8192); assert(ConfigurationManager::decode(raw, doc));
    return ProvisionCrypto::sign(NODE_PROVISIONING_SECRET, ConfigurationManager::requestMessage(doc.as<JsonVariantConst>(), std::string(32, 'a')));
}
void checkResponse(const ESP8266WebServer& http, const std::string& binding, const char* status, const char* error = "") {
    assert(http.status == 200);
    DynamicJsonDocument doc(2048); assert(!deserializeJson(doc, http.response.c_str()));
    assert(doc["success"] == true && doc["status"] == status && doc["errorCode"] == error);
    const std::string message = "RESPONSE\n" + binding + "\n" + std::to_string(doc["configurationId"].as<int>()) +
        "\n" + std::to_string(doc["version"].as<int>()) + "\n" + doc["payloadHash"].as<const char*>() + "\n" + status + "\n" + error;
    assert(ProvisionCrypto::equal(doc["signature"].as<const char*>(), ProvisionCrypto::sign(NODE_PROVISIONING_SECRET, message)));
    assert(http.response.find(NODE_PROVISIONING_SECRET) == std::string::npos);
    assert(http.responseHeaders.at("Cache-Control") == "no-store");
}
}

int main(int argc, char**) {
    if (argc > 1) {
        // Line-oriented mock HTTP adapter for cross-language Pi/firmware protocol verification.
        MemoryStore store; MeasurementQueue queue(store); assert(queue.begin());
        DriverRegistry drivers; ConfigurationManager manager(store, drivers); assert(manager.begin());
        TimeManager time; ApiServer api(queue, time, drivers, &manager); api.begin();
        auto& http = *ESP8266WebServer::instance;
        for (std::string line; std::getline(std::cin, line);) {
            DynamicJsonDocument request(16384); assert(!deserializeJson(request, line));
            http.headers.clear(); http.args.clear();
            for (JsonPairConst header : request["headers"].as<JsonObjectConst>())
                http.headers[header.key().c_str()] = header.value().as<const char*>();
            if (!request["body"].isNull()) {
                std::string body; serializeJson(request["body"], body); http.args["plain"] = body;
                http.headers["Content-Type"] = "application/json";
            }
            if (request["advanceMs"].is<unsigned long>()) HardwareStub::now += request["advanceMs"].as<unsigned long>();
            if (request["sample"] == true) {
                Measurement reading; assert(manager.sample(reading));
                reading.uptimeMs = 1000; reading.timeSynced = true; reading.measuredAt = 1735689600;
                assert(queue.append(reading) == SaveResult::Saved);
            }
            for (JsonPairConst argument : request["args"].as<JsonObjectConst>())
                http.args[argument.key().c_str()] = argument.value().as<const char*>();
            const char* path = request["path"] | "/api/node/config";
            http.request(path, request["method"] == "PUT" ? HTTP_PUT : request["method"] == "POST" ? HTTP_POST : HTTP_GET);
            DynamicJsonDocument response(16384); response["status"] = http.status; response["body"] = http.response.c_str();
            std::string output; serializeJson(response, output); std::cout << output << std::endl;
        }
        return 0;
    }
    // Independent Python hashlib/hmac wire vector, including nonce, ordering and no terminal newline.
    assert(signature(envelope(10, 1, "{\"schemaVersion\":1}")) ==
        "133739a476974ede1091e80c7f2cf263f8971499fe79b00ee2254f65b6fd312b");
    assert(ProvisionCrypto::hash("abc") == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    // RFC 4231 test case 1; uses the same BearSSL C sources as firmware.
    assert(ProvisionCrypto::sign(std::string(20, '\x0b'), "Hi There") ==
        "b0344c61d8db38535ca8afceaf0bf12b881dc200c9833da726e9376c2e32cff7");
    assert(!ProvisionCrypto::equal(std::string(64, 'a'), std::string(63, 'a') + "b"));

    FaultStore store;
    MeasurementQueue queue(store); assert(queue.begin());
    Measurement historical; historical.reading.temperature = 27.5; historical.reading.soilMoisture = 42;
    assert(queue.append(historical) == SaveResult::Saved);
    const auto queueFiles = store.files;
    DriverRegistry drivers; ConfigurationManager manager(store, drivers); assert(manager.begin());
    TimeManager time; ApiServer api(queue, time, drivers, &manager); api.begin();
    auto& http = *ESP8266WebServer::instance;
    const std::string nonce(32, 'a');
    http.request("/api/node/config"); assert(http.status == 401);
    http.headers["X-Device-Code"] = Config::DEVICE_CODE;
    http.headers["X-Device-Token"] = Secrets::DEVICE_SECRET;
    http.headers["X-Provisioning-Nonce"] = nonce;
    http.headers["X-Provisioning-Signature"] = std::string(64, '0');
    http.request("/api/node/config"); assert(http.status == 401);
    http.headers["X-Provisioning-Signature"] = ProvisionCrypto::sign(NODE_PROVISIONING_SECRET, std::string("GET\n") + Config::DEVICE_CODE + "\n" + nonce);
    http.request("/api/node/config"); checkResponse(http, nonce, "NONE");

    const auto first = envelope(10, 1, payload());
    http.headers["Content-Type"] = "application/json";
    http.args["plain"] = first;
    http.headers["X-Provisioning-Signature"] = ProvisionCrypto::sign(Secrets::DEVICE_SECRET, "wrong key");
    http.request("/api/node/config", HTTP_PUT); assert(http.status == 401);
    assert(manager.current().id == 0 && store.files == queueFiles);
    const auto firstSignature = signature(first);
    http.headers["X-Provisioning-Signature"] = firstSignature;
    ESP.freeHeap = 1000;
    http.request("/api/node/config", HTTP_PUT); assert(http.status == 503);
    assert(manager.current().id == 0 && store.files == queueFiles);
    ESP.freeHeap = 40000;
    // A physical node with a pending queue reported 23912 free bytes before PUT.
    // Leave room for the HTTP parser and exercise the signed two-driver v2 path.
    {
        FaultStore constrained;
        DriverRegistry pair;
        ConfigurationManager target(constrained, pair);
        assert(target.begin());
        ApiServer endpoint(queue, time, pair, &target);
        endpoint.begin();
        auto& wire = *ESP8266WebServer::instance;
        wire.headers = http.headers;
        DynamicJsonDocument plan(4096);
        assert(!deserializeJson(plan, payload(5, 60000)));
        plan["measurementSchemaVersion"] = 2;
        plan["sensors"][0]["serial"] = "SENSOR-DHT11-LOT-DHT11-20261214-0001";
        plan["sensors"][1]["serial"] = "SENSOR-SOIL-RES-LOT-SOIL-20261214-0001";
        plan["sensors"][0]["channels"]["TEMPERATURE"] = "mf01_4_air_temperature";
        plan["sensors"][0]["channels"]["HUMIDITY"] = "mf01_4_air_humidity";
        plan["sensors"][1]["channels"]["SOIL_MOISTURE"] = "mf01_5_soil_moisture";
        plan["sensors"][1]["configuration"]["dryAdc"] = 950;
        plan["sensors"][1]["configuration"]["wetAdc"] = 350;
        std::string json; serializeJson(plan, json);
        const auto packet = envelope(1, 1, json);
        const auto sig = signature(packet);
        wire.args["plain"] = packet;
        wire.headers["X-Provisioning-Signature"] = sig;
        ESP.freeHeap = 19000;
        wire.request("/api/node/config", HTTP_PUT);
        checkResponse(wire, sig, "APPLIED");
        assert(target.dynamic() && constrained.files.at("/node-config.json") == packet);
        assert(store.files == queueFiles);
        DriverRegistry restartDrivers;
        ConfigurationManager restart(constrained, restartDrivers);
        assert(restart.begin() && restart.dynamic() && restart.current().id == 1);
#if !DEMO_MODE
        Measurement calibrated;
        HardwareStub::adc = 650;
        assert(restart.sample(calibrated) && calibrated.measurementCount == 3);
        assert(!strcmp(calibrated.measurements[2].channelCode, "mf01_5_soil_moisture"));
        assert(calibrated.measurements[2].value == 50);
        HardwareStub::adc = 1024;
        assert(restart.sample(calibrated) && isnan(calibrated.measurements[2].value));
#endif
        ESP8266WebServer::instance = &http;
        ESP.freeHeap = 40000;
    }
    http.request("/api/node/config", HTTP_PUT); checkResponse(http, firstSignature, "APPLIED");
    assert(manager.current().id == 10 && manager.interval() == 12000);
#if !DEMO_MODE
    assert(HardwareStub::dhtPin == 5);
    HardwareStub::adc = 600; assert(drivers.read().soilMoisture == 50);
#endif
    for (const auto& file : queueFiles) assert(store.files.at(file.first) == file.second);
    const int writes = store.writes;
    // Lost ACK retry must neither rewrite flash nor initialize drivers again.
    const int begins = HardwareStub::dhtBegins;
    http.request("/api/node/config", HTTP_PUT); checkResponse(http, firstSignature, "APPLIED");
    assert(store.writes == writes && HardwareStub::dhtBegins == begins);
    assert(manager.apply(envelope(9, 99, payload())).error == "STALE_CONFIGURATION");
    assert(manager.apply(envelope(10, 2, payload())).error == "STALE_CONFIGURATION");
    assert(manager.apply(envelope(10, 1, payload(12))).error == "STALE_CONFIGURATION");
    assert(manager.apply(envelope(11, 2, payload(), std::string(64, '0'))).error == "HASH_MISMATCH");

    DynamicJsonDocument changed(8192); assert(!deserializeJson(changed, payload()));
    changed["sensorNodeCode"] = "OTHER";
    std::string raw; serializeJson(changed, raw);
    assert(manager.apply(envelope(11, 2, raw)).error == "WRONG_TARGET");
    changed["sensorNodeCode"] = Config::DEVICE_CODE;
    changed["sensors"][0]["channels"]["TEMPERATURE"] = "newTemperature";
    raw.clear(); serializeJson(changed, raw);
    assert(manager.apply(envelope(11, 2, raw)).status == "ERROR");
    assert(manager.apply(envelope(11, 2, payload(0))).status == "ERROR");

    const auto next = envelope(11, 2, payload(12, 22000));
    const auto committed = store.files.at("/node-config.json");
    for (const char* path : {"/node-config.staged", "/node-config.json"}) {
        store.failedWrite = path;
        assert(manager.apply(next).error == "STORAGE_FAILURE");
        assert(store.files.at("/node-config.json") == committed);
        assert(manager.current().id == 10 && manager.interval() == 12000 && manager.ready());
#if !DEMO_MODE
        assert(HardwareStub::dhtPin == 5);
#endif
        store.failedWrite.clear();
    }
    store.failedRead = "/node-config.staged";
    assert(manager.apply(next).error == "STORAGE_FAILURE"); store.failedRead.clear();
    store.corruptRead = "/node-config.staged";
    assert(manager.apply(next).error == "STORAGE_FAILURE"); store.corruptRead.clear();
    const auto available = store.available; store.available = 0;
    assert(manager.apply(next).error == "STORAGE_FAILURE"); store.available = available;

    // A power cut after staging leaves the last durable configuration active.
    store.crashAfterWrite = "/node-config.staged";
    try { manager.apply(next); assert(false); } catch (const std::runtime_error&) {}
    store.crashAfterWrite.clear();
    DriverRegistry recoveredDrivers; ConfigurationManager recovered(store, recoveredDrivers);
    assert(recovered.begin() && recovered.current().id == 10 && recovered.interval() == 12000);
    // A cut after the atomic commit but before ACK recovers the new config.
    store.crashAfterWrite = "/node-config.json";
    try { recovered.apply(next); assert(false); } catch (const std::runtime_error&) {}
    store.crashAfterWrite.clear();
    DriverRegistry finalDrivers; ConfigurationManager finalManager(store, finalDrivers);
    assert(finalManager.begin() && finalManager.current().id == 11 && finalManager.interval() == 22000);
    assert(finalManager.apply(next).status == "APPLIED");
    assert(finalManager.apply(first).error == "STALE_CONFIGURATION");
    for (const auto& file : queueFiles) assert(store.files.at(file.first) == file.second);
    Measurement reread; assert(queue.readAt(0, reread));
    assert(reread.sequence == historical.sequence && reread.reading.temperature == 27.5 && reread.reading.soilMoisture == 42);

    // Explicit v2 remapping is accepted and legacy requests still reject it.
    DynamicJsonDocument dynamic(8192); assert(!deserializeJson(dynamic, payload()));
    dynamic["measurementSchemaVersion"] = 2;
    dynamic["sensors"][0]["channels"]["TEMPERATURE"] = "canopyTemperature";
    std::string dynamicRaw; serializeJson(dynamic, dynamicRaw);
    assert(finalManager.apply(envelope(12, 3, dynamicRaw)).status == "APPLIED");

    Measurement fresh; assert(finalManager.sample(fresh));
    assert(fresh.schemaVersion == 2 && fresh.measurementCount == 3);
    assert(fresh.configurationId == 12 && fresh.configurationVersion == 3);
    assert(!strcmp(fresh.measurements[0].sensorInstanceCode, "DHT-001"));
    assert(!strcmp(fresh.measurements[0].channelCode, "canopyTemperature"));
    fresh.timeSynced = true; fresh.measuredAt = 1796392800; fresh.uptimeMs = 700;
    assert(queue.append(fresh) == SaveResult::Saved);
    const auto frozen = store.files.at("/pending/0000000002.rec");
    dynamic["sensors"][0]["channels"]["TEMPERATURE"] = "newCanopy";
    dynamicRaw.clear(); serializeJson(dynamic, dynamicRaw);
    assert(finalManager.apply(envelope(13, 4, dynamicRaw)).status == "APPLIED");
    assert(store.files.at("/pending/0000000002.rec") == frozen);
    MeasurementQueue mixedRestart(store); assert(mixedRestart.begin() && mixedRestart.pendingCount() == 2);
    assert(mixedRestart.readAt(0, reread) && reread.schemaVersion == 1 && reread.sequence == 1);
    assert(mixedRestart.readAt(1, reread) && reread.schemaVersion == 2 && reread.sequence == 2);
    assert(reread.configurationId == 12 && reread.measuredAt == 1796392800 && reread.uptimeMs == 700);
    assert(!strcmp(reread.measurements[0].channelCode, "canopyTemperature"));
    assert(finalManager.sample(fresh) && !strcmp(fresh.measurements[0].channelCode, "newCanopy"));
    DriverRegistry dynamicDrivers; ConfigurationManager dynamicRestart(store, dynamicDrivers);
    assert(dynamicRestart.begin() && dynamicRestart.sample(fresh) && fresh.configurationId == 13);
    assert(!strcmp(fresh.measurements[0].channelCode, "newCanopy"));
#if !DEMO_MODE
    HardwareStub::temperature = NAN;
    assert(dynamicRestart.sample(fresh) && isnan(fresh.measurements[0].value));
#endif
    // Same sensor serial cannot be reused across installed drivers; no ambiguous identity.
    dynamic["sensors"][1]["serial"] = "DHT-001";
    dynamicRaw.clear(); serializeJson(dynamic, dynamicRaw);
    assert(dynamicRestart.apply(envelope(14, 5, dynamicRaw)).status == "ERROR");
    dynamic["sensors"][1]["serial"] = "SOIL-001";
    dynamic["sensors"][0]["channels"]["HUMIDITY"] = "newCanopy";
    dynamicRaw.clear(); serializeJson(dynamic, dynamicRaw);
    assert(dynamicRestart.apply(envelope(14, 5, dynamicRaw)).status == "ERROR");
    dynamic["sensors"][0]["channels"]["HUMIDITY"] = "humidity";
    dynamic["sensors"][1]["channels"]["SOIL_MOISTURE"] = "newCanopy";
    dynamicRaw.clear(); serializeJson(dynamic, dynamicRaw);
    assert(dynamicRestart.apply(envelope(14, 5, dynamicRaw)).status == "ERROR");
    dynamic["sensors"][1]["channels"]["SOIL_MOISTURE"] = "soilMoisture";
    dynamic["sensors"][0]["channels"]["UNCOMPILED"] = "another";
    dynamicRaw.clear(); serializeJson(dynamic, dynamicRaw);
    assert(dynamicRestart.apply(envelope(14, 5, dynamicRaw)).status == "ERROR");
    // Two devices of one driver type must have independent identity and pins.
    dynamic["sensors"][0]["channels"].remove("UNCOMPILED");
    auto list = dynamic["sensors"].as<JsonArray>();
    assert(list.add(list[0]));
    auto second = list[2].as<JsonObject>();
    second["channels"]["TEMPERATURE"] = "temp2"; second["channels"]["HUMIDITY"] = "humidity2";
    second["setupId"] = 21; second["serialId"] = 12;
    auto applyThree = [&]() {
        std::string raw; serializeJson(dynamic, raw);
        return dynamicRestart.apply(envelope(14, 5, raw));
    };
    assert(applyThree().status == "ERROR"); // duplicate serial and GPIO
    second["serial"] = "DHT-002";
    assert(applyThree().status == "ERROR"); // duplicate GPIO
    second["configuration"]["pin"] = 4; second["pins"]["data"] = "4";
    second["serial"] = "DHT-001";
    assert(applyThree().status == "ERROR");
    second["serial"] = "DHT-002"; second["channels"]["HUMIDITY"] = "humidity";
    assert(applyThree().status == "ERROR");
    second["channels"]["HUMIDITY"] = "humidity2";
    assert(applyThree().status == "APPLIED");
    assert(dynamicRestart.begin() && dynamicRestart.sample(fresh));
    assert(fresh.measurementCount == 5 && dynamicDrivers.size() == 2);
    assert(!strcmp(fresh.measurements[3].sensorInstanceCode, "DHT-002"));
    assert(!strcmp(fresh.measurements[4].channelCode, "humidity2"));
#if !DEMO_MODE
    HardwareStub::temperature = 26;
    HardwareStub::failedDhtPin = 4;
    assert(dynamicRestart.sample(fresh) && fresh.measurements[0].value == 26);
    assert(isnan(fresh.measurements[3].value) && isnan(fresh.measurements[4].value));
    assert(!strcmp(dynamicDrivers.reported(0).health().status, "READ_ERROR"));
    HardwareStub::failedDhtPin = -1;
#endif
    MemoryStore testDisk = store;
    MeasurementQueue directQueue(testDisk); assert(directQueue.begin());
    ApiServer direct(directQueue, time, dynamicDrivers, &dynamicRestart); direct.begin();
    auto& endpoint = *ESP8266WebServer::instance;
    endpoint.headers = http.headers;
    endpoint.headers["X-Device-Code"] = Config::DEVICE_CODE;
    endpoint.headers["X-Device-Token"] = Secrets::DEVICE_SECRET;
    endpoint.headers["Content-Type"] = "application/json";
    endpoint.headers["X-Provisioning-Nonce"] = nonce;
    delay(2100);
    assert(time.synchronize(1796392800, millis()));
    auto cursor = directQueue.sequenceCursor();
    const auto proof = ProvisionCrypto::sign(NODE_PROVISIONING_SECRET,
        std::string("GROUND\n") + Config::DEVICE_CODE + "\n" + nonce + "\n14\n5\n" +
        dynamicRestart.current().hash + "\n" + std::to_string(cursor) + "\n1796392820");
    endpoint.args["plain"] = "{\"cursor\":" + std::to_string(cursor) + ",\"expiresAt\":1796392820}";
    const char* route = "/api/node/installation-sample";
    endpoint.headers["X-Provisioning-Signature"] = "bad";
    endpoint.request(route, HTTP_POST); assert(endpoint.status == 401);
    endpoint.headers["X-Provisioning-Signature"] = proof;
    const auto baseline = testDisk.files;
    endpoint.request(route, HTTP_POST);
    assert(endpoint.status == 200 && directQueue.sequenceCursor() == cursor + 1);
    assert(directQueue.pendingCount() == 2 && endpoint.response.find("humidity2") != std::string::npos);
    for (auto& file : testDisk.files) if (file.first.find("/sequence") != 0) assert(file.second == baseline.at(file.first));
    delay(2100);
    endpoint.request(route, HTTP_POST);
    assert(endpoint.response.find("busy") != std::string::npos && directQueue.sequenceCursor() == cursor + 1);
    // Known predecessor configuration restores physical settings, stays v1 and is never rewritten.
    MemoryStore upgradeStore;
    DynamicJsonDocument previous(8192); assert(!deserializeJson(previous, payload(12, 16000)));
    previous["firmwareVersion"] = "1.2.0";
    std::string previousRaw; serializeJson(previous, previousRaw);
    const auto oldEnvelope = envelope(20, 1, previousRaw);
    upgradeStore.files["/node-config.json"] = oldEnvelope;
    DriverRegistry upgradeDrivers; ConfigurationManager upgrade(upgradeStore, upgradeDrivers);
    assert(upgrade.begin() && upgrade.interval() == 16000);
    assert(upgrade.sample(fresh) && fresh.schemaVersion == 1);
    assert(upgradeStore.files.at("/node-config.json") == oldEnvelope);
#if !DEMO_MODE
    assert(HardwareStub::dhtPin == 12);
#endif
    assert(upgrade.apply(envelope(21, 2, previousRaw)).error == "CAPABILITY_MISMATCH");
    previous["firmwareVersion"] = "9.9.9";
    previousRaw.clear(); serializeJson(previous, previousRaw);
    upgradeStore.files["/node-config.json"] = envelope(22, 3, previousRaw);
    ConfigurationManager unknown(upgradeStore, upgradeDrivers); assert(!unknown.begin());

    // A corrupt committed file is preserved, never formatted or reported applied.
    store.files["/node-config.json"] = "corrupt";
    ConfigurationManager corrupt(store, finalDrivers); assert(!corrupt.begin());
    assert(!corrupt.ready() && corrupt.current().status == "ERROR");
    assert(corrupt.apply(next).error == "STORAGE_FAILURE");
    assert(store.files.at("/node-config.json") == "corrupt");
    for (const auto& file : queueFiles) assert(store.files.at(file.first) == file.second);
    // A signed transfer commits only settings. Previous records remain readable
    // only in their original namespace, even if the HTTP response was lost.
    MemoryStore disk;
    DeviceSettings settings(disk);
    assert(settings.begin() == DeviceSettingsState::Missing);
    auto source = RuntimeSettings::get();
    source.deviceCode = "MF01-SG-2"; source.nodeId = 3; source.farmId = 4; source.zoneId = 5;
    source.gatewaySsid = "fixture"; source.gatewayPassword = "fixture-password";
    source.gatewayBaseUrl = "http://192.168.4.1"; source.deviceSecret = "fixture-token";
    source.provisioningSecret = std::string(64,'a');
    assert(!settings.save(source)); RuntimeSettings::activate(source);
    MeasurementQueue original(disk); assert(original.begin());
    Measurement sample; sample.reading.temperature = 26;
    assert(original.append(sample) == SaveResult::Saved);
    disk.files["/node-config.json"] = "original";
    auto files = disk.files;
    auto otherFarm = source; otherFarm.farmId = 7;
    assert(std::string(settings.save(otherFarm)) == "IDENTITY_LOCKED");
    ApiServer transfer(original,time,drivers,&manager,&settings); transfer.begin();
    auto& wire = *ESP8266WebServer::instance;
    const std::string old = "MF01-SG-2\n3\n4\n5";
    const auto request = ProvisionCrypto::sign(source.provisioningSecret,"REQUEST\n" + nonce + "\n" + old);
    wire.headers["X-Device-Code"] = source.deviceCode.c_str();
    wire.headers["X-Device-Token"] = source.deviceSecret.c_str();
    wire.headers["X-Provisioning-Nonce"] = nonce;
    wire.headers["X-Provisioning-Signature"] = request;
    wire.request("/api/node/rebind"); assert(wire.status == 200);
    DynamicJsonDocument reply(512); assert(!deserializeJson(reply,wire.response.c_str()));
    std::string challenge = reply["challenge"].as<const char*>();
    const std::string scope = old + "\nMF01-SG-2-R22\n6\n7\n8";
    const auto auth = ProvisionCrypto::sign(source.provisioningSecret,"REBIND\n" + nonce + "\n" + challenge + "\n" + scope);
    wire.headers["Content-Type"] = "application/json";
    wire.args["plain"] = R"({"deviceCode":"MF01-SG-2-R22","nodeId":6,"farmId":7,"zoneId":8})";
    wire.request("/api/node/rebind",HTTP_PUT); assert(wire.status == 401 && !transfer.restartRequired());
    wire.headers["X-Provisioning-Signature"] = auth;
    wire.request("/api/node/rebind",HTTP_PUT); assert(wire.status == 200 && transfer.restartRequired());
    wire.request("/api/node/rebind",HTTP_PUT); assert(wire.status == 401);
    DeviceSettings reboot(disk);
    assert(reboot.begin() == DeviceSettingsState::Ready && reboot.get().storageNode == 6);
    assert(reboot.get().deviceSecret == ProvisionCrypto::sign(source.provisioningSecret,"TOKEN\n" + scope));
    assert(reboot.get().gatewayPassword == source.gatewayPassword && reboot.get().farmId == 7);
    RuntimeSettings::activate(reboot.get());
    DeploymentStore nextDisk(disk); nextDisk.selectNode(6);
    MeasurementQueue nextQueue(nextDisk); assert(nextQueue.begin() && nextQueue.pendingCount() == 0);
    assert(nextQueue.append(sample) == SaveResult::Saved && sample.sequence > original.reservedThrough());
    assert(nextQueue.acknowledge("MF01-SG-2-1") == AckResult::NotPending);
    for (const auto& file : files) if (file.first.find("/device-settings") != 0) assert(disk.files.at(file.first) == file.second);
    puts("provisioning_api_test: crypto, auth, signed ACK, retry/replay, validation, faults, crash recovery and queue preservation passed");
}

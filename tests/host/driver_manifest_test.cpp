#include <ArduinoJson.h>
#include <cassert>
#include <cstdio>
#include <cstring>
#include "protocol/DriverManifest.h"
#include "drivers/DriverRegistry.h"

int main() {
    DriverRegistry registry;
    assert(registry.size() == 2);
    assert(registry.find("DHT11") != nullptr);
    assert(registry.find("SOIL_MOISTURE") != nullptr);
    assert(registry.find("DHT22") == nullptr);
    assert(registry.find("dht11") == nullptr);
    assert(registry.find(nullptr) == nullptr);
    assert(registry.at(2) == nullptr);
    DynamicJsonDocument doc(DriverManifest::CAPACITY);
    assert(DriverManifest::build(doc, registry));
    assert(doc["schemaVersion"] == 1);
    assert(doc["boardType"] == "ESP8266");
    assert(doc["demoMode"].as<bool>() == bool(DEMO_MODE));
    assert(doc["drivers"].size() == 2);
    auto dht = doc["drivers"][0];
    assert(dht["driverCode"] == "DHT11");
    assert(dht["configured"] == true);
    assert(dht["health"]["status"] == "NOT_INITIALIZED");
    assert(dht["measurements"][0]["measurementCode"] == "TEMPERATURE");
    assert(dht["measurements"][0]["defaultChannelCode"] == "temperature");
    assert(dht["measurements"][1]["defaultChannelCode"] == "humidity");
    assert(dht["supportedBoardTypes"][0] == "ESP8266");
    assert(dht["requiredPins"][0] == "data");
    assert(dht["pinConstraints"]["data"][0] == 4);
    assert(dht["configurationSchema"]["properties"]["pin"]["default"] == 4);
    assert(doc["drivers"][1]["measurements"][0]["defaultChannelCode"] == "soilMoisture");
    assert(doc["drivers"][1]["requiredPins"][0] == "adc");
    assert(doc["drivers"][1]["configurationSchema"]["properties"]["dryAdc"]["default"] == 800);
    assert(doc["drivers"][1]["configurationSchema"]["properties"]["wetAdc"]["default"] == 350);
    assert(doc["drivers"][1]["configurationSchema"]["additionalProperties"] == false);
    assert(registry.begin());
    assert(DriverManifest::build(doc, registry));
    assert(doc["drivers"][0]["health"]["status"] == (DEMO_MODE ? "SIMULATED" : "READY"));
    char wire[DriverManifest::MAX_RESPONSE_BYTES];
    const auto length = serializeJson(doc, wire, sizeof(wire));
    assert(length < sizeof(wire));
    assert(strstr(wire, "secret") == nullptr && strstr(wire, "token") == nullptr);
    DynamicJsonDocument parsed(DriverManifest::CAPACITY);
    assert(!deserializeJson(parsed, wire));
    assert(parsed["drivers"].size() == 2);
    assert(parsed["drivers"][0]["configurationSchema"]["properties"]["pin"]["default"] == 4);
    assert(parsed["drivers"][0]["measurements"][0]["unit"] == "\xC2\xB0" "C");
    DynamicJsonDocument tooSmall(32);
    assert(!DriverManifest::build(tooSmall, registry));
    printf("driver_manifest_test: passed (%u bytes JSON, %u bytes pool)\n",
           unsigned(length), unsigned(doc.memoryUsage()));
}

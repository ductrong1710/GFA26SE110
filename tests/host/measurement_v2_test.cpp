#include "protocol/MeasurementCodec.h"
#include <cassert>
#include <cstdio>

int main() {
    DynamicJsonDocument doc(4096);
    const char* raw = R"({"schemaVersion":2,"recordId":"SENSOR-001-42","deviceCode":"SENSOR-001","sequence":42,"measuredAt":1796392800,"timeSynced":true,"uptimeMs":9000,"state":"PENDING","configurationId":10,"configurationVersion":2,"configurationHash":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","measurements":[{"sensorInstanceCode":"DHT-001","channelCode":"canopyTemperature","value":29.5,"qualityStatus":"VALID"},{"sensorInstanceCode":"DHT-001","channelCode":"canopyHumidity","value":null,"qualityStatus":"SENSOR_ERROR"}]})";
    assert(!deserializeJson(doc, raw));
    Measurement record;
    assert(MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    DynamicJsonDocument output(4096);
    MeasurementCodec::toJson(record, output.to<JsonObject>());
    assert(output["schemaVersion"] == 2 && output["recordId"] == "SENSOR-001-42");
    assert(output["configurationId"] == 10 && output["configurationVersion"] == 2);
    assert(output["measurements"][0]["channelCode"] == "canopyTemperature");
    assert(output["measurements"][1]["value"].isNull());
    assert(!output.containsKey("temperature"));
    doc["measurements"][1]["qualityStatus"] = "VALID";
    assert(!MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    doc["measurements"][1]["qualityStatus"] = "SENSOR_ERROR";
    doc["measurements"][1]["channelCode"] = "canopyTemperature";
    assert(!MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    doc["measurements"][1]["sensorInstanceCode"] = "OTHER-SENSOR";
    assert(!MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    doc["schemaVersion"] = 3;
    assert(!MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    assert(!deserializeJson(doc, raw));
    doc["measurements"][0]["sensorInstanceCode"] = std::string(65, 'x');
    assert(!MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    doc["measurements"][0]["sensorInstanceCode"] = "sensor/other";
    assert(!MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    assert(!deserializeJson(doc, raw));
    doc["configurationHash"] = std::string(64, 'z');
    assert(!MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    assert(!deserializeJson(doc, raw));
    doc["recordId"] = "SENSOR-001-43";
    assert(!MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    assert(!deserializeJson(doc, raw));
    doc["measurements"][0]["value"] = 1e20;
    assert(!MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    assert(!deserializeJson(doc, raw));
    doc["measurements"][0]["channelCode"] = std::string(64, 'x');
    doc["measurements"][0]["sensorInstanceCode"] = std::string(64, 'y');
    assert(MeasurementCodec::fromJson(doc.as<JsonObjectConst>(), record));
    puts("measurement_v2_test: passed");
}

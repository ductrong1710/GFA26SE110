#include "network/ApiServer.h"
#include "MemoryStore.h"
#include "Credentials.h"
#include <DHT.h>
#include <cassert>
#include <cstdio>

int main() {
    MemoryStore store;
    MeasurementQueue queue(store);
    assert(queue.begin());
    TimeManager time;
    DriverRegistry registry;
    assert(registry.begin());
    ApiServer api(queue, time, registry);
    api.begin();
    auto& http = *ESP8266WebServer::instance;
    http.request("/api/node/drivers");
    assert(http.status == 401);
    assert(http.response.find("drivers") == std::string::npos);
    http.headers["X-Device-Code"] = Config::DEVICE_CODE;
    http.headers["X-Device-Token"] = "wrong";
    http.request("/api/node/drivers");
    assert(http.status == 401);
    http.headers["X-Device-Token"] = Secrets::DEVICE_SECRET;
    http.headers["X-Device-Code"] = "another-node";
    http.request("/api/node/drivers");
    assert(http.status == 401);
    http.headers["X-Device-Code"] = Config::DEVICE_CODE;
    http.request("/api/node/drivers");
    assert(http.status == 200);
    assert(http.responseHeaders["Cache-Control"] == "no-store");
    DynamicJsonDocument doc(4096);
    assert(!deserializeJson(doc, http.response.c_str()));
    assert(doc["drivers"].size() == 2);
    assert(doc["success"] == true && doc["boardType"] == "ESP8266");
    assert(http.response.find(Secrets::DEVICE_SECRET) == std::string::npos);
    assert(HardwareStub::dhtReads == 0 && HardwareStub::adcReads == 0);
    http.request("/api/node/drivers", HTTP_POST);
    assert(http.status == 404);
    http.request("/api/node/info");
    assert(http.status == 200);
    assert(!deserializeJson(doc, http.response.c_str()));
    assert(doc["deviceCode"] == Config::DEVICE_CODE && !doc.containsKey("drivers"));
    assert(doc["sequenceCursor"] == 0);
    for (unsigned i = 0; i < 12; ++i) {
        Measurement record;
        assert(queue.append(record) == SaveResult::Saved);
    }
    http.request("/api/node/info");
    assert(!deserializeJson(doc, http.response.c_str()) && doc["sequenceCursor"] == 12);
    http.args["limit"] = "1";
    http.request("/api/node/data");
    assert(!deserializeJson(doc, http.response.c_str()) && doc["records"][0]["sequence"] == 1);
    assert(!doc.containsKey("afterSequence"));
    http.args["afterSequence"] = "10";
    http.request("/api/node/data");
    assert(!deserializeJson(doc, http.response.c_str()) && doc["records"][0]["sequence"] == 11);
    assert(doc["afterSequence"] == 10 && doc["count"] == 1);
    http.args["afterSequence"] = "4294967295";
    http.request("/api/node/data");
    assert(!deserializeJson(doc, http.response.c_str()) && doc["count"] == 0);
    for (const char* value : {"-1", "", "4294967296", "3.0"}) {
        http.args["afterSequence"] = value;
        http.request("/api/node/data");
        assert(http.status == 400);
    }
    assert(queue.pendingCount() == 12);
    puts("driver_api_test: passed (real handlers, mock HTTP transport)");
}

#pragma once
#include <ESP8266WebServer.h>
#include <ArduinoJson.h>
#include "storage/MeasurementQueue.h"
#include "settings/DeviceSettings.h"
#include "time/TimeManager.h"
#include "drivers/DriverRegistry.h"
#include "provisioning/ConfigurationManager.h"
class ApiServer {
public:
    ApiServer(MeasurementQueue& queue, TimeManager& time, const DriverRegistry& drivers, ConfigurationManager* configuration = nullptr,
              DeviceSettings* settings = nullptr)
        : queue_(queue), time_(time), drivers_(drivers), configuration_(configuration), settings_(settings) {}
    bool restartRequired() const { return restart_; }
    void begin();
    void stop() { server_.stop(); }
    void handleClient() { server_.handleClient(); }
private:
    ESP8266WebServer server_{Config::HTTP_PORT};
    MeasurementQueue& queue_;
    TimeManager& time_;
    const DriverRegistry& drivers_;
    ConfigurationManager* configuration_;
    DynamicJsonDocument doc_{Config::RECORD_JSON_CAPACITY};
    char output_[Config::MAX_RECORD_BYTES + 32]{};
    bool routesReady_ = false, restart_ = false;
    DeviceSettings* settings_;
    std::string transferChallenge_;
    uint32_t challengeAt_ = 0;
    void rebind(bool write);
    bool authenticate();
    bool body();
    void info();
    void data();
    void ack();
    void health();
    void setTime();
    void drivers();
    bool provisioningAuth();
    void installationSample();
    void configuration(bool write);
    void send(int status = 200);
    void error(int status, const char* code, const char* message);
};

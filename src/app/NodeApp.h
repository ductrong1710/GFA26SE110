#pragma once
#include "storage/StorageManager.h"
#include "sensors/SensorManager.h"
#include "storage/MeasurementQueue.h"
#include "network/ApiServer.h"
#include "network/WiFiManager.h"
#include "network/GatewayClient.h"
class NodeApp {
public:
    void begin();
    void update();
private:
    StorageManager storage_;
    MeasurementQueue queue_{storage_};
    SensorManager sensors_;
    ConfigurationManager configuration_{storage_, sensors_.drivers()};
    TimeManager time_;
    WiFiManager wifi_;
    GatewayClient gateway_{wifi_};
    ApiServer api_{queue_,time_,sensors_.drivers(), &configuration_};
    uint32_t lastSample_ = 0;
    uint32_t lastDhtLog_ = 0;
    RetryTimer maintenance_;
};

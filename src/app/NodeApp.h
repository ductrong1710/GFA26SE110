#pragma once
#include "storage/StorageManager.h"
#include "sensors/SensorManager.h"
#include "storage/MeasurementQueue.h"
#include "network/ApiServer.h"
#include "network/WiFiManager.h"
#include "network/GatewayClient.h"
#include "settings/DeviceSettings.h"
#include "setup/SetupPortal.h"
class NodeApp {
public:
    void begin();
    void update();
private:
    StorageManager storage_;
    DeviceSettings settings_{storage_};
    SetupPortal portal_{settings_};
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
    bool initialized_ = false, buttonArmed_ = false, buttonHeld_ = false;
    bool restarting_ = false;
    uint32_t buttonStarted_ = 0, restartStarted_ = 0;
    void openSetup();
    void checkSetupButton();
};

#pragma once
#include "storage/StorageManager.h"
#include "storage/DeploymentStore.h"
#include "sensors/SensorManager.h"
#include "storage/MeasurementQueue.h"
#include "network/ApiServer.h"
#include "network/WiFiManager.h"
#include "network/GatewayClient.h"
#include "settings/DeviceSettings.h"
#include "setup/SetupPortal.h"
#include "setup/WirelessSetup.h"
#include <memory>
class NodeApp {
public:
    void begin();
    void update();
private:
    StorageManager storage_;
    DeviceSettings settings_{storage_};
    SetupPortal portal_{settings_};
    std::unique_ptr<WirelessSetup> wireless_;
    DeploymentStore deployment_{storage_};
    MeasurementQueue queue_{deployment_};
    SensorManager sensors_;
    ConfigurationManager configuration_{deployment_, sensors_.drivers()};
    TimeManager time_;
    WiFiManager wifi_;
    GatewayClient gateway_{wifi_};
    ApiServer api_{queue_,time_,sensors_.drivers(), &configuration_, &settings_};
    uint32_t lastSample_ = 0;
    uint32_t lastDhtLog_ = 0;
    RetryTimer maintenance_;
    bool initialized_ = false, buttonArmed_ = false, buttonHeld_ = false;
    bool restarting_ = false;
    uint32_t buttonStarted_ = 0, restartStarted_ = 0;
    void openSetup();
    void checkSetupButton();
};

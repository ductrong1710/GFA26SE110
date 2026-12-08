#pragma once
#include "settings/DeviceSettings.h"
#ifdef SMARTFARM_HOST_TEST_LEGACY_SETTINGS
#include "Config.h"
#include "Credentials.h"
#if __has_include("ProvisioningSecret.h")
#include "ProvisioningSecret.h"
#endif
#endif
namespace RuntimeSettings {
inline DeviceSettingsData& storage() {
    static DeviceSettingsData data = [] {
        DeviceSettingsData result;
#ifdef SMARTFARM_HOST_TEST_LEGACY_SETTINGS
        result.deviceCode = Config::DEVICE_CODE;
        result.nodeId = Config::NODE_ID; result.farmId = Config::FARM_ID; result.zoneId = Config::ZONE_ID;
        result.gatewaySsid = Config::GATEWAY_SSID; result.gatewayBaseUrl = Config::GATEWAY_BASE_URL;
        result.deviceSecret = Secrets::DEVICE_SECRET;
#ifdef NODE_PROVISIONING_SECRET
        result.provisioningSecret = NODE_PROVISIONING_SECRET;
#endif
#endif
        return result;
    }();
    return data;
}
inline const DeviceSettingsData& get() { return storage(); }
inline void activate(const DeviceSettingsData& data) { storage() = data; }
}

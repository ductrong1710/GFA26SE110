#pragma once
#include "storage/RecordStore.h"
#include <string>
#include <stdint.h>

struct DeviceSettingsData {
    std::string deviceCode, gatewaySsid, gatewayPassword, gatewayBaseUrl;
    std::string deviceSecret, provisioningSecret;
    int nodeId = 0, farmId = 0, zoneId = 0;
    // Non-zero only for signed moves. The original filesystem stays in place.
    int storageNode = 0;
    uint32_t sequenceFloor = 0;
};
enum class DeviceSettingsState { Missing, Ready, Corrupt, StorageError, LegacyLocked };
class DeviceSettings {
public:
    explicit DeviceSettings(RecordStore& store) : store_(store) {}
    DeviceSettingsState begin();
    DeviceSettingsState state() const { return state_; }
    const DeviceSettingsData& get() const { return data_; }
    // nullptr means saved; callers activate only after a controlled restart.
    const char* save(const DeviceSettingsData& data);
    static const char* validate(const DeviceSettingsData& data);
private:
    friend class ApiServer;
    friend class WirelessSetup;
    const char* persist(const DeviceSettingsData& next);
    const char* reassign(const DeviceSettingsData& next);
    RecordStore& store_;
    DeviceSettingsData data_;
    DeviceSettingsState state_ = DeviceSettingsState::StorageError;
};

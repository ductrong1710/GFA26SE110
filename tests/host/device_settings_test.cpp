#include "MemoryStore.h"
#include "settings/DeviceSettings.h"
#include <cassert>
#include <cstring>

DeviceSettingsData validSettings() {
    DeviceSettingsData d;
    d.deviceCode = "SENSOR-NEW"; d.nodeId = 7; d.farmId = 2; d.zoneId = 3;
    d.gatewaySsid = "UAV_GATEWAY"; d.gatewayPassword = "wifi-password";
    d.gatewayBaseUrl = "http://192.168.4.1:80"; d.deviceSecret = "collection-token";
    d.provisioningSecret = "independent-provisioning-key-32-bytes";
    return d;
}
struct FaultStore : MemoryStore {
    bool corruptStage = false, failCommit = false, failCommittedReadback = false;
    bool writeAtomic(const char* p, const char* b, size_t n) override {
        if (failCommit && !strcmp(p, "/device-settings.json")) return false;
        if (!MemoryStore::writeAtomic(p,b,n)) return false;
        if (corruptStage && !strcmp(p, "/device-settings.staged")) files[p] += "x";
        if (failCommittedReadback && !strcmp(p, "/device-settings.json")) failRead = true;
        return true;
    }
};
int main() {
    FaultStore store; DeviceSettings settings(store); auto data = validSettings();
    assert(settings.begin() == DeviceSettingsState::Missing);
    auto bad = data; bad.deviceCode = "invalid code";
    assert(settings.save(bad)); assert(store.files.empty());
    store.failWrite = true; assert(settings.save(data)); store.failWrite = false;
    store.corruptStage = true; assert(settings.save(data));
    assert(!store.files.count("/device-settings.json")); store.corruptStage = false;
    assert(!settings.save(data)); assert(settings.state() == DeviceSettingsState::Ready);
    DeviceSettings restarted(store); assert(restarted.begin() == DeviceSettingsState::Ready);
    assert(restarted.get().deviceCode == data.deviceCode);
    const auto committed = store.files["/device-settings.json"];
    for (int field = 0; field < 4; ++field) {
        bad = data;
        if (field == 0) bad.deviceCode = "OTHER";
        if (field == 1) ++bad.nodeId;
        if (field == 2) ++bad.farmId;
        if (field == 3) ++bad.zoneId;
        assert(restarted.save(bad)); assert(store.files["/device-settings.json"] == committed);
    }
    store.files["/pending/0000000001.rec"] = "pending evidence";
    store.files["/sequence0"] = "high-water evidence";
    auto changed = data; changed.gatewayPassword = "changed-password";
    store.failCommit = true; assert(restarted.save(changed));
    assert(restarted.get().gatewayPassword == data.gatewayPassword);
    assert(store.files["/device-settings.json"] == committed); store.failCommit = false;
    DeviceSettings afterFailedCommit(store); assert(afterFailedCommit.begin() == DeviceSettingsState::Ready);
    assert(afterFailedCommit.get().gatewayPassword == data.gatewayPassword);
    assert(!restarted.save(changed));
    assert(store.files["/pending/0000000001.rec"] == "pending evidence");
    assert(store.files["/sequence0"] == "high-water evidence");
    store.files["/device-settings.json"][20] ^= 1;
    DeviceSettings corrupt(store); assert(corrupt.begin() == DeviceSettingsState::Corrupt);
    const auto damaged = store.files; assert(corrupt.save(data)); assert(store.files == damaged);
    for (const char* p : {"/identity", "/sequence0", "/sequence1.tmp", "/node-config.json", "/node-config.staged", "/pending/1.rec", "/acked/1.rec"}) {
        MemoryStore legacy; legacy.files[p] = "evidence"; DeviceSettings locked(legacy);
        assert(locked.begin() == DeviceSettingsState::LegacyLocked);
        assert(locked.save(data)); assert(legacy.files.size() == 1);
    }
    MemoryStore unreadable; unreadable.failRead = true; DeviceSettings failed(unreadable);
    assert(failed.begin() == DeviceSettingsState::StorageError); assert(failed.save(data));
    for (const char* url : {"https://host", "http://user@host", "http://host?x", "http://host/#x", "http://host:0", "http://host:65536", "http://-host", "http://host..name", "http://host\\path"}) {
        bad = data; bad.gatewayBaseUrl = url; assert(DeviceSettings::validate(bad));
    }
    bad = data; bad.provisioningSecret = bad.deviceSecret; assert(DeviceSettings::validate(bad));
    bad = data; bad.gatewayPassword = "short"; assert(DeviceSettings::validate(bad));
    bad = data; bad.deviceSecret = std::string("a\0b",3); assert(DeviceSettings::validate(bad));
    for (const char* token : {" collection-token", "collection-token ", " "}) {
        MemoryStore tokenStore; DeviceSettings tokenSettings(tokenStore);
        assert(tokenSettings.begin() == DeviceSettingsState::Missing);
        bad = data; bad.deviceSecret = token;
        const char* error = tokenSettings.save(bad);
        assert(error && !strcmp(error,"INVALID_DEVICE_SECRET"));
        assert(tokenStore.files.empty());
    }
    FaultStore readback; DeviceSettings pending(readback); assert(pending.begin() == DeviceSettingsState::Missing);
    readback.failCommittedReadback = true; assert(pending.save(data));
    assert(pending.state() == DeviceSettingsState::StorageError); assert(pending.get().deviceCode.empty());
    assert(pending.save(changed)); readback.failRead = false;
    DeviceSettings committedDespiteReadback(readback);
    assert(committedDespiteReadback.begin() == DeviceSettingsState::Ready);
    assert(committedDespiteReadback.get().deviceCode == data.deviceCode);
    MemoryStore interrupted; interrupted.files["/device-settings.staged"] = "uncommitted bytes";
    interrupted.files["/device-settings.json.tmp"] = "interrupted write";
    DeviceSettings first(interrupted); assert(first.begin() == DeviceSettingsState::Missing);
    assert(!first.save(data));
    interrupted.files["/device-settings.json"] += "garbage";
    const auto evidence = interrupted.files; assert(first.save(changed)); assert(interrupted.files == evidence);
    MemoryStore race; DeviceSettings firstRace(race); assert(firstRace.begin() == DeviceSettingsState::Missing);
    race.files["/sequence1"] = "identity appeared"; assert(firstRace.save(data));
    assert(race.files.size() == 1);
}

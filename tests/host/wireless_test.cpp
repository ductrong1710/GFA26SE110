#include "setup/WirelessSetup.h"
#include "MemoryStore.h"
#include <cassert>
#include <iostream>

int main(int argc, char**) {
    MemoryStore store;
    DeviceSettings settings(store);
    assert(settings.begin()==DeviceSettingsState::Missing);
    const bool transfer=argc>=3;
    if (transfer) {
        DeviceSettingsData old;
        old.nodeId=1; old.deviceCode="ESP-OLD"; old.farmId=7; old.zoneId=8;
        old.deviceSecret=std::string(64,'x'); old.provisioningSecret=std::string(64,'y');
        old.gatewayBaseUrl="http://192.168.4.1"; old.gatewaySsid="old"; old.gatewayPassword="fixture-old";
        assert(!settings.save(old));
        store.files["/pending/1.json"]="old sample";
        store.files["/sequence"]="old sequence";
    }
    WirelessSetup portal(settings);
    if (transfer) {
        assert(!portal.begin());
        assert(portal.beginTransfer(640));
    } else assert(portal.begin());
    auto& s=*ESP8266WebServer::instance;
    assert(WiFi.apSsid=="SmartFarm-Link-ABC123");
    s.headers["Host"]="192.168.8.1";
    s.headers["Content-Type"]="application/json";
    ESP8266WebServer::clientLocalAddress=IPAddress(192,168,8,1);
    s.request("/api/setup/settings",HTTP_POST);
    assert(s.status==409);
    s.args["plain"]="{}";
    s.request("/link/save",HTTP_POST);
    assert(s.status==409 && !portal.saved());
    if (argc==1) {
        s.args["plain"]=R"({"session":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","commit":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"})";
        ESP.maxFreeBlock=6000; // Plenty of total heap, no contiguous BearSSL stack.
        s.request("/link/begin",HTTP_POST);
        assert(s.status==409 && !portal.saved());
        ESP.maxFreeBlock=24000;
        s.request("/link/begin",HTTP_POST);
        assert(s.status==200);
        s.request("/link/begin",HTTP_POST);
        assert(s.status==409);
        s.args["plain"]=R"({"public":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"})";
        s.request("/link/reveal",HTTP_POST);
        assert(s.status==409);
        portal.loop(false);
        assert(!portal.active() && settings.state()==DeviceSettingsState::Missing);
        return 0;
    }
    // Line protocol for the Pi cross-language test. Only synthetic fixtures.
    std::string line;
    while (std::getline(std::cin,line)) {
        if (line=="DISK_FULL") {
            store.available=1;
            continue;
        }
        if (line=="FLASH") {
            HardwareStub::now+=30000;
            portal.loop(false); portal.loop(true);
            HardwareStub::now+=300;
            portal.loop(false);
            continue;
        }
        const auto pos=line.find(' ');
        s.args["plain"]=line.substr(pos+1);
        s.request(("/link/"+line.substr(0,pos)).c_str(),HTTP_POST);
        std::cout<<s.status<<" "<<s.response<<std::endl;
    }
    if (transfer) {
        assert(store.files.at("/pending/1.json")=="old sample" && store.files.at("/sequence")=="old sequence");
        DeviceSettings reboot(store);
        assert(reboot.begin()==DeviceSettingsState::Ready);
        if (portal.saved()) {
            assert(reboot.get().storageNode==6 && reboot.get().sequenceFloor==640);
            assert(reboot.get().farmId==2 && reboot.get().zoneId==3 && reboot.get().gatewaySsid==std::string(32,'"'));
        } else assert(reboot.get().deviceCode=="ESP-OLD" && reboot.get().storageNode==0);
    }
    if (portal.saved()) {
        DeviceSettings restarted(store);
        assert(restarted.begin()==DeviceSettingsState::Ready);
        assert(restarted.get().deviceCode=="ESP-A");
        WirelessSetup locked(restarted);
        assert(!locked.begin());
    } else if (!transfer) assert(settings.state()==DeviceSettingsState::Missing);
}

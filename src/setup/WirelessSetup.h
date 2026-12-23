#pragma once
#include "settings/DeviceSettings.h"
#include <ESP8266WebServer.h>

// Configured boards require a deliberate physical transfer gesture and a signed permit.
class WirelessSetup {
public:
    explicit WirelessSetup(DeviceSettings& settings): settings_(settings) {}
    bool begin();
    bool beginTransfer(uint32_t reservedThrough);
    void stop();
    void loop(bool pressed);
    bool active() const { return active_; }
    bool saved() const { return state_ == Saved; }
private:
    enum State { Idle, Committed, Compare, Confirmed, Closed, Saved } state_ = Idle;
    DeviceSettings& settings_;
    ESP8266WebServer server_{80};
    bool transfer_ = false;
    uint32_t floor_ = 0;
    std::string sessionText_;
    bool eligible() const;
    std::string boardProof() const;
    bool commit(DeviceSettingsData& next, const char* permit);
    bool active_ = false, armed_ = false, down_ = false;
    uint32_t opened_ = 0, started_ = 0, display_ = 0, pressed_ = 0;
    unsigned char session_[16]{}, secret_[32]{}, pub_[32]{}, salt_[32]{}, keys_[100]{};
    std::string commitment_;
    char digits_[7]{};
    void request(State step);
    void blink(bool pressed);
    bool derive(unsigned char peer[32]);
    bool decrypt(unsigned char* message, size_t length);
    bool apply(unsigned char* message, size_t length);
    void reply(const char* field, const unsigned char* data);
    void reject();
};

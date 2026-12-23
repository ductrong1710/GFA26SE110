#include "app/NodeApp.h"
#include "Logger.h"
#include "settings/RuntimeSettings.h"
void NodeApp::begin() {
    Serial.begin(Config::SERIAL_BAUD_RATE);
    Logger::log("NODE", "Boot");
    pinMode(0, INPUT_PULLUP);
    WiFi.persistent(false);
    WiFi.mode(WIFI_OFF);
    storage_.begin();
    const auto state = settings_.begin();
    if (state != DeviceSettingsState::Ready) {
        Logger::log("SETUP", state == DeviceSettingsState::Missing ? "Local setup required" : "Settings recovery required; files preserved");
        if (state == DeviceSettingsState::Missing) {
            wireless_.reset(new (std::nothrow) WirelessSetup(settings_));
            if (wireless_ && !wireless_->begin()) wireless_.reset();
        }
        return;
    }
    RuntimeSettings::activate(settings_.get());
    deployment_.selectNode(settings_.get().storageNode);
    if (!queue_.begin()) Logger::log("ERROR", "Queue recovery failed; stored files preserved");
    if (queue_.healthy()) Serial.printf("[STORAGE] Recovered %u pending records\n", static_cast<unsigned int>(queue_.pendingCount()));
    if (!configuration_.begin()) Logger::log("ERROR", "Configuration recovery failed; queue preserved, sampling stopped");
    wifi_.begin();
    api_.begin();
    initialized_ = true;
    lastSample_ = millis();
    lastDhtLog_ = lastSample_;
}
void NodeApp::openSetup() {
    if (wireless_) { wireless_->stop(); wireless_.reset(); }
    api_.stop();
    if (!portal_.begin() && initialized_) { wifi_.begin(); api_.begin(); }
}
void NodeApp::checkSetupButton() {
    // Require release after boot/activation; holding GPIO0 during reset enters the ROM loader.
    if (digitalRead(0) != LOW) {
        const uint32_t held=millis()-buttonStarted_;
        const bool transfer=buttonHeld_ && held>=2500 && held<4000;
        buttonArmed_=true; buttonHeld_=false;
        if (transfer && initialized_ && !wireless_ && !portal_.active() && queue_.healthy()) {
            // Pause sampling and all old gateway traffic until reboot or timeout.
            api_.stop();
            wireless_.reset(new (std::nothrow) WirelessSetup(settings_));
            if (!wireless_ || !wireless_->beginTransfer(queue_.reservedThrough())) {
                wireless_.reset();
                wifi_.begin(); api_.begin();
            }
        }
        return;
    }
    if (!buttonArmed_) return;
    if (!buttonHeld_) { buttonHeld_ = true; buttonStarted_ = millis(); }
    if (uint32_t(millis() - buttonStarted_) < 5000) return;
    buttonArmed_ = false; buttonHeld_ = false;
    if (!portal_.active()) openSetup();
}
void NodeApp::update() {
    if (restarting_) {
        if (uint32_t(millis() - restartStarted_) >= 750) { if (wireless_) wireless_->stop(); else portal_.stop(); ESP.restart(); }
        yield(); return;
    }
    checkSetupButton();
    if (wireless_) {
        wireless_->loop(digitalRead(0)==LOW);
        if (wireless_->saved()) { restarting_=true; restartStarted_=millis(); }
        else if (!wireless_->active()) {
            wireless_.reset();
            if (initialized_) { wifi_.begin(); api_.begin(); }
        }
        yield(); return;
    }
    if (portal_.active()) {
        portal_.loop();
        if (portal_.saved()) {
            // Let the HTTP success response drain before restarting with durable settings.
            restarting_ = true; restartStarted_ = millis();
        } else if (!portal_.active() && initialized_) { wifi_.begin(); api_.begin(); }
        yield(); return;
    }
    if (!initialized_) { yield(); return; }
    time_.update(millis());
    api_.handleClient();
    if (api_.restartRequired()) { restarting_ = true; restartStarted_ = millis(); return; }
    wifi_.update();
    if (RuntimeSettings::get().storageNode && !configuration_.dynamic()) {
        gateway_.update(); yield(); return;
    }
    const uint32_t now = millis();
    // The DHT library caches a read for 2 s. A debug read must not supply
    // the next schema-v2 record with values acquired before its timestamp.
    if (configuration_.ready() && !configuration_.dynamic() && now - lastDhtLog_ >= Config::DHT_LOG_INTERVAL_MS) {
        lastDhtLog_ = now;
        sensors_.logDhtReading();
        sensors_.logSoilReading();
    }
    if (maintenance_.due(now,1000)) { queue_.update(); maintenance_.mark(now); }
    if (configuration_.ready() && now - lastSample_ >= configuration_.interval() && configuration_.scheduledReadAvailable(now)) {
        lastSample_ = now;
        Measurement record;
        if (!configuration_.sample(record)) { gateway_.update(); yield(); return; }
        if (configuration_.dynamic()) lastSample_ = millis();
        record.uptimeMs = now;
        time_.update(now);
        record.timeSynced = time_.synced();
        record.measuredAt = time_.unixTime();
        const SaveResult result = queue_.append(record);
        if (result == SaveResult::Saved) {
            Serial.printf("[SENSOR] Measurement created: %s-%lu\n", RuntimeSettings::get().deviceCode.c_str(), static_cast<unsigned long>(record.sequence));
            Serial.printf("[STORAGE] Saved %s-%lu\n", RuntimeSettings::get().deviceCode.c_str(), static_cast<unsigned long>(record.sequence));
        } else Logger::log("ERROR", result == SaveResult::Full ? "Storage full; pending records preserved, sample not stored" : "Measurement not stored; storage/sequence error");
    }
    gateway_.update();
    yield();
}

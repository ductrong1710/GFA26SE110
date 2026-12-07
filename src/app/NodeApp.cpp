#include "app/NodeApp.h"
#include "Logger.h"
void NodeApp::begin() {
    Serial.begin(Config::SERIAL_BAUD_RATE);
    Logger::log("NODE", "Boot");
    if (storage_.begin() && !queue_.begin()) Logger::log("ERROR", "Queue recovery failed; stored files preserved");
    if (queue_.healthy()) Serial.printf("[STORAGE] Recovered %u pending records\n", static_cast<unsigned int>(queue_.pendingCount()));
    if (!configuration_.begin()) Logger::log("ERROR", "Configuration recovery failed; queue preserved, sampling stopped");
    wifi_.begin();
    api_.begin();
    lastSample_ = millis();
    lastDhtLog_ = lastSample_;
}
void NodeApp::update() {
    time_.update(millis());
    api_.handleClient();
    wifi_.update();
    const uint32_t now = millis();
    if (configuration_.ready() && now - lastDhtLog_ >= Config::DHT_LOG_INTERVAL_MS) {
        lastDhtLog_ = now;
        sensors_.logDhtReading();
        sensors_.logSoilReading();
    }
    if (maintenance_.due(now,1000)) { queue_.update(); maintenance_.mark(now); }
    if (configuration_.ready() && now - lastSample_ >= configuration_.interval()) {
        lastSample_ = now;
        Measurement record;
        if (!configuration_.sample(record)) { gateway_.update(); yield(); return; }
        record.uptimeMs = now;
        time_.update(now);
        record.timeSynced = time_.synced();
        record.measuredAt = time_.unixTime();
        const SaveResult result = queue_.append(record);
        if (result == SaveResult::Saved) {
            Serial.printf("[SENSOR] Measurement created: %s-%lu\n", Config::DEVICE_CODE, static_cast<unsigned long>(record.sequence));
            Serial.printf("[STORAGE] Saved %s-%lu\n", Config::DEVICE_CODE, static_cast<unsigned long>(record.sequence));
        } else Logger::log("ERROR", result == SaveResult::Full ? "Storage full; pending records preserved, sample not stored" : "Measurement not stored; storage/sequence error");
    }
    gateway_.update();
    yield();
}

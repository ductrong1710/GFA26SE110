#pragma once
#include "Config.h"
#include "Models.h"
#include "storage/RecordStore.h"
#include <ArduinoJson.h>
enum class SaveResult { Saved, Full, Error, SequenceExhausted };
enum class AckResult { Acked, NotPending, Error };
class MeasurementQueue {
public:
    explicit MeasurementQueue(RecordStore& store) : store_(store) {}
    bool begin();
    // Reserve a unique ID for direct test reads without enqueueing the sample.
    SaveResult assignSequence(Measurement& record);
    SaveResult append(Measurement& record);
    bool readAt(size_t index, Measurement& record);
    AckResult acknowledge(const char* recordId);
    void update();
    size_t pendingCount() const { return count_; }
    // May jump over reserved IDs on restart. Never use it as an ACK.
    uint32_t reservedThrough() const { return reserved_; }
    uint32_t sequenceCursor() const { return next_; }
    size_t firstAfter(uint32_t sequence) const;
    bool healthy() const { return healthy_; }
    bool full() const { return full_; }
private:
    RecordStore& store_;
    // Queue operations run serially from setup/loop and HTTP handlers. Keeping
    // scratch storage here leaves the 4 KB ESP8266 stack for LittleFS/Wi-Fi.
    StaticJsonDocument<Config::RECORD_JSON_CAPACITY> recordDoc_;
    char frame_[Config::MAX_RECORD_BYTES];
    uint32_t pending_[Config::MAX_LOCAL_RECORDS]{};
    size_t count_ = 0;
    bool healthy_ = false, full_ = false;
    uint32_t next_ = 0, reserved_ = 0;
    unsigned int slot_ = 0;
    static bool scan(const char* path, void* context);
    bool load(const char* path, Measurement& record);
    int latestLayout_ = 0;
    bool writeCompact(const char* path, const Measurement& record);
    bool expandCompact();
    bool reserve();
};

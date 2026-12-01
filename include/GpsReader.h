#pragma once
#include "Config.h"
#include <stddef.h>
class GpsReader {
public:
    bool feed(char ch, uint32_t now);
    void tick(uint32_t now);
    const char* sentence() const { return line_; }
    bool connected(uint32_t now) const;
    bool hasFix(uint32_t now) const;
    uint32_t rejected = 0;
private:
    int validate(uint32_t now); // 0 invalid, 1 forward, 2 valid unsupported sentence.
    char line_[Config::maxNmea + 1] = {};
    size_t length_ = 0;
    bool collecting_ = false, cr_ = false, seen_ = false;
    bool ggaValid_ = false, rmcValid_ = false;
    bool paired_ = false;
    uint32_t pairedAt_ = 0;
    uint32_t lastByte_ = 0, lastSentence_ = 0, ggaAt_ = 0, rmcAt_ = 0;
    char ggaEpoch_[16] = {}, rmcEpoch_[16] = {};
};

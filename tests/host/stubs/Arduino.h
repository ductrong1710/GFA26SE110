#pragma once
#include <cstdint>
#include <cstddef>
#include <math.h>
#include <string>
#include <algorithm>
#include <cctype>
#include <cmath>
using std::isnan;
using std::isfinite;
constexpr int A0 = 17;
constexpr int LED_BUILTIN=2, OUTPUT=1, HIGH=1, LOW=0;
inline void pinMode(int,int) {}
inline void digitalWrite(int,int) {}
#define PROGMEM
namespace HardwareStub {
extern int adc;
extern int adcReads;
extern const int* adcSequence;
extern int randomReads;
extern int lastAnalogPin;
extern unsigned long now;
}
inline int analogRead(int pin) {
    HardwareStub::lastAnalogPin = pin;
    ++HardwareStub::adcReads;
    return HardwareStub::adcSequence ? *HardwareStub::adcSequence++ : HardwareStub::adc;
}
inline long random(long min, long max) {
    ++HardwareStub::randomReads;
    return (min + max - 1) / 2;
}
struct SerialStub { template<class... Args> void printf(const char*, Args...) {} };
extern SerialStub Serial;
inline unsigned long millis() { return HardwareStub::now; }
inline void delay(unsigned long ms) { HardwareStub::now += ms; }
inline void yield() {}
class String : public std::string {
public:
    String() = default;
    using std::string::string;
    String(const std::string& value) : std::string(value) {}
    bool reserve(size_t size) { std::string::reserve(size); return true; }
    size_t write(uint8_t value) { push_back(char(value)); return 1; }
    size_t write(const uint8_t* data, size_t size) { append(reinterpret_cast<const char*>(data), size); return size; }
    void remove(size_t at) { erase(at); }
    void toLowerCase() { std::transform(begin(), end(), begin(), [](unsigned char c) { return std::tolower(c); }); }
    int indexOf(char c) const { const auto at = find(c); return at == npos ? -1 : int(at); }
    String substring(size_t from, size_t to) const { return substr(from, to - from); }
    void trim() {
        const auto start = find_first_not_of(" \r\n\t");
        if (start == npos) { clear(); return; }
        *this = substr(start, find_last_not_of(" \r\n\t") - start + 1);
    }
};

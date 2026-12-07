#pragma once
#include <cstdint>
constexpr uint8_t DHT11 = 11;
namespace HardwareStub {
extern float temperature;
extern float humidity;
extern int dhtBegins;
extern int dhtReads;
extern int dhtPin;
extern int dhtType;
}
class DHT {
public:
    DHT(uint8_t pin, uint8_t type) : pin_(pin), type_(type) {}
    void begin() {
        ++HardwareStub::dhtBegins;
        HardwareStub::dhtPin = pin_; HardwareStub::dhtType = type_;
    }
    float readTemperature() { ++HardwareStub::dhtReads; return HardwareStub::temperature; }
    float readHumidity() { ++HardwareStub::dhtReads; return HardwareStub::humidity; }
private:
    uint8_t pin_, type_;
};

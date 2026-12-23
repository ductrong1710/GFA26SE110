#include <Arduino.h>
#include <DHT.h>
#include <cassert>
#include <cstdio>
#include "drivers/DriverRegistry.h"
#include "protocol/MeasurementCodec.h"
#include "sensors/SensorManager.h"

int main() {
    SensorManager manager;
    assert(manager.begin());
#if !DEMO_MODE
    HardwareStub::adc = 650;
#endif
    auto reading = manager.readSensors();
#if DEMO_MODE
    assert(reading.temperature >= 25 && reading.temperature <= 35);
    assert(reading.humidity >= 50 && reading.humidity <= 90);
    assert(reading.soilMoisture >= 20 && reading.soilMoisture <= 80);
    assert(HardwareStub::dhtBegins == 0 && HardwareStub::dhtReads == 0 && HardwareStub::adcReads == 0);
    assert(HardwareStub::randomReads == 3);
#else
    assert(HardwareStub::dhtPin == 4 && HardwareStub::dhtType == 11);
    assert(HardwareStub::lastAnalogPin == A0);
    assert(reading.temperature == 28.5f && reading.humidity == 65 && reading.soilMoisture == 50);
    assert(HardwareStub::adcReads == 7);
    const int spikes[] = {1024, 664, 660, 2, 664, 665, 680};
    HardwareStub::adcSequence = spikes;
    reading = manager.readSensors();
    assert(HardwareStub::adcReads == 14 && fabsf(reading.soilMoisture - 47.66667f) < 0.001f);
    const int mixed[] = {0, 1024, 2, 1021, 600, 601, 602};
    HardwareStub::adcSequence = mixed;
    reading = manager.readSensors();
    HardwareStub::adcSequence = nullptr;
    assert(isnan(reading.soilMoisture));
    assert(strcmp(manager.drivers().find("SOIL_MOISTURE")->health().errorCode, "ADC_INVALID") == 0);
    HardwareStub::adc = 980;
    assert(manager.readSensors().soilMoisture == 0);
    HardwareStub::temperature = NAN;
    HardwareStub::humidity = 101;
    HardwareStub::adc = 0;
    reading = manager.readSensors();
    assert(isnan(reading.temperature) && isnan(reading.humidity) && isnan(reading.soilMoisture));
    assert(strcmp(manager.drivers().find("DHT11")->health().errorCode, "READ_FAILED") == 0);
    assert(strcmp(manager.drivers().find("SOIL_MOISTURE")->health().errorCode, "ADC_INVALID") == 0);
    HardwareStub::temperature = 81;
    HardwareStub::humidity = 55;
    HardwareStub::adc = 1023;
    reading = manager.readSensors();
    assert(isnan(reading.temperature) && reading.humidity == 55 && isnan(reading.soilMoisture));
    HardwareStub::temperature = 28;
    HardwareStub::adc = 350;
    reading = manager.readSensors();
    assert(reading.temperature == 28 && reading.soilMoisture == 100);
    assert(manager.drivers().find("DHT11")->health().errorCode == nullptr);
#endif
    assert(isnan(reading.lightIntensity) && isnan(reading.ph) && isnan(reading.waterLevel) && isnan(reading.batteryVoltage));
    Dht11Driver disabled(false, 4);
    assert(disabled.begin());
    SensorReading unchanged;
    disabled.read(unchanged);
    assert(isnan(unchanged.temperature) && isnan(unchanged.humidity));
    assert(!disabled.configured());
    assert(strcmp(disabled.health().status, "DISABLED") == 0);
    SoilMoistureDriver disabledSoil(false);
    assert(disabledSoil.begin());
    const auto beforeAdc = HardwareStub::adcReads;
    disabledSoil.read(unchanged);
    assert(isnan(unchanged.soilMoisture) && HardwareStub::adcReads == beforeAdc);
    Dht11Driver badPin(true, 6); // Flash pin must never be initialized/read.
    const auto before = HardwareStub::dhtBegins;
    assert(!badPin.begin());
    badPin.read(unchanged);
    assert(HardwareStub::dhtBegins == before);
    assert(strcmp(badPin.health().errorCode, "INVALID_PIN") == 0);
    SoilMoistureDriver badCalibration(true, 350, 350, 2, 1021);
    assert(!badCalibration.begin());
    badCalibration.read(unchanged);
    assert(isnan(unchanged.soilMoisture));
    SoilMoistureDriver badRails(true, 800, 350, 1021, 2);
    assert(!badRails.begin());
#if !DEMO_MODE
    SoilMoistureDriver reversed(true, 350, 800, 2, 1021);
    assert(reversed.begin());
    HardwareStub::adc = 350;
    reversed.read(unchanged);
    assert(unchanged.soilMoisture == 0);
    HardwareStub::adc = 800;
    reversed.read(unchanged);
    assert(unchanged.soilMoisture == 100);
#endif
    Dht11Driver uninitialized;
    uninitialized.read(unchanged);
    assert(isnan(unchanged.temperature));
    // Real driver output still serializes using the existing fixed record contract.
    Measurement record;
    record.sequence = 1; record.reading = reading;
    StaticJsonDocument<1536> doc;
    MeasurementCodec::toJson(record, doc.to<JsonObject>());
    assert(doc.containsKey("temperature") && doc.containsKey("soilMoisture"));
    assert(doc["lightIntensity"].isNull() && !doc.containsKey("measurements"));
    puts("driver_read_test: passed");
}

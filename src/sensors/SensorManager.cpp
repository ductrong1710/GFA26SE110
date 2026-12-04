#include "sensors/SensorManager.h"
#include "Logger.h"
bool SensorManager::begin() {
    Logger::log("SENSOR", DEMO_MODE ? "DEMO_MODE enabled; simulated sensors use the normal data path" : "Physical sensor mode");
    const bool valid = drivers_.begin();
    if (!valid) Logger::log("WARN", "Invalid sensor configuration; affected driver disabled");
    return valid;
}
void SensorManager::logDhtReading() {
    if (auto driver = drivers_.find("DHT11")) driver->logReading();
}
void SensorManager::logSoilReading() {
    if (auto driver = drivers_.find("SOIL_MOISTURE")) driver->logReading();
}
SensorReading SensorManager::readSensors() {
    Logger::log("SENSOR", "Reading sensors");
    return drivers_.read();
}

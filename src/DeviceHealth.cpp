#include "DeviceHealth.h"
void DeviceHealth::received(const GpsReader& gps,uint32_t now) {
    gpsConnected=gps.connected(now); gpsFix=gps.hasFix(now);
}

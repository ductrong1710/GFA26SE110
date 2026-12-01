#pragma once
#include <stdint.h>
#ifndef GPS_UART_RX
#define GPS_UART_RX 16
#endif
#ifndef GPS_UART_TX
#define GPS_UART_TX 17
#endif
#ifndef GPS_UART_BAUD
#define GPS_UART_BAUD 9600
#endif
#ifndef GPS_PI_IP
#define GPS_PI_IP "192.168.4.1"
#endif
#ifndef GPS_UDP_PORT
#define GPS_UDP_PORT 5005
#endif
namespace Config {
constexpr uint32_t gpsTimeoutMs = 3000;
constexpr uint32_t heartbeatMs = 3000;
constexpr uint32_t helloMs = 2000;
constexpr uint32_t challengeMs = 3000;
constexpr uint32_t renewalMs = 30000;
constexpr unsigned maxNmea = 128;
constexpr unsigned maxPacket = 768;
}
static_assert(GPS_UDP_PORT > 0 && GPS_UDP_PORT <= 65535 &&
              GPS_UDP_PORT != 8889 && GPS_UDP_PORT != 8890 &&
              GPS_UDP_PORT != 11111 && GPS_UDP_PORT != 80, "Reserved UDP port");

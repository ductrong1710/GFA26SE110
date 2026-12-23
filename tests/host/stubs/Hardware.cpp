#include "Arduino.h"
#include "DHT.h"
#include "ESP8266WiFi.h"
#include "ESP8266WebServer.h"
namespace HardwareStub {
unsigned long now = 1000;
int adc = 575, adcReads = 0, randomReads = 0, lastAnalogPin = -1;
const int* adcSequence = nullptr;
float temperature = 28.5f, humidity = 65.0f;
int failedDhtPin = -1;
int dhtBegins = 0, dhtReads = 0, dhtPin = -1, dhtType = -1;
}
SerialStub Serial;
WiFiStub WiFi;
EspStub ESP;
ESP8266WebServer* ESP8266WebServer::instance = nullptr;
IPAddress ESP8266WebServer::clientLocalAddress{192,168,4,1};

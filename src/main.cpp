#include <Arduino.h>
#include "app/NodeApp.h"
NodeApp app;
void setup() { app.begin(); }
void loop() { app.update(); }

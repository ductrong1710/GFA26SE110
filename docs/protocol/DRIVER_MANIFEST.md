# Driver manifest — schema 1, firmware 1.1.0

Historical Phase4 examples below remain unchanged. Current firmware1.3.0 also supports [provisioning](PROVISIONING_PROTOCOL.md) and opt-in [measurement v2](DYNAMIC_MEASUREMENTS.md); Pi relays capability observations and Backend Admin publication is separate. Do not use the historical "not implemented" statements as the current roadmap status.

Implemented in IoT Phase 4. This is local, authenticated capability discovery, not provisioning or a Backend catalog.

## Request and response

`GET http://<node-ip>/api/node/drivers`

Use `X-Device-Code` matching `Config::DEVICE_CODE` and `X-Device-Token` matching the private node secret. If `REQUIRE_GATEWAY_AUTH` is enabled, the existing gateway code/token checks also apply. Never put tokens in a URL. Credentials and Wi-Fi passwords are absent from the manifest. HTTP security on the local network is unchanged; this is not a public Internet endpoint.

Success is HTTP 200, `Content-Type: application/json`, `Cache-Control: no-store`:

```json
{
  "success": true,
  "schemaVersion": 1,
  "boardType": "ESP8266",
  "firmwareVersion": "1.1.0",
  "demoMode": false,
  "drivers": [
    {
      "driverCode": "DHT11",
      "driverVersion": "1.0.0",
      "displayName": "DHT11",
      "interfaceType": "DIGITAL",
      "supportedBoardTypes": ["ESP8266"],
      "measurements": [
        {"measurementCode": "TEMPERATURE", "defaultChannelCode": "temperature", "unit": "°C"},
        {"measurementCode": "HUMIDITY", "defaultChannelCode": "humidity", "unit": "%"}
      ],
      "requiredPins": ["data"],
      "pinConstraints": {"data": [4, 5, 12, 13, 14]},
      "configurationSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "enabled": {"type": "boolean", "default": true},
          "pin": {"type": "integer", "enum": [4, 5, 12, 13, 14], "default": 4}
        },
        "required": ["enabled", "pin"]
      },
      "configured": true,
      "health": {"status": "READY", "errorCode": null}
    }
  ]
}
```

The example shows just the DHT11 entry. The actual array also contains `SOIL_MOISTURE` version 1.0.0, `ANALOG`, required pin `adc` constrained to `A0`, and measurement `SOIL_MOISTURE` → `soilMoisture` → `%`. Its schema describes enabled/pin/dryAdc/wetAdc/disconnectedLow/disconnectedHigh. Defaults: enabled=true, pin=A0, dry=800, wet=350, low=2, high=1021. ADC integers are 0..1023; both calibration points must be strictly inside the low/high rails and distinct. Reversed dry/wet orientation is supported. Rail readings are unavailable rather than a false 0%/100% reading.

Schema defaults describe recommended settings, not the device's current configuration. `configured` reports whether the compiled `Config.h` enables the driver. An enabled driver with bad settings still appears with `INVALID_CONFIGURATION`; it never initializes/reads that hardware. Disabled drivers remain supported and appear as `DISABLED`. These are drivers, not SensorInstance records; runtime configuration is a later phase. There is no POST configuration endpoint.

Health statuses: `NOT_INITIALIZED`, `DISABLED`, `READY`, `SIMULATED`, `INVALID_CONFIGURATION`, `READ_ERROR`. READY means initialization or the last read succeeded, not a current probe or a freshness guarantee. Errors: `INVALID_PIN`, `INVALID_CALIBRATION`, `READ_FAILED`, `ADC_INVALID`; successful reads clear prior read errors. GET does not trigger a measurement. Demo mode never initializes physical DHT or reads ADC; the enabled flags apply in demo as well.

Missing/invalid node identity or token: HTTP 401 with the existing error envelope. Unsupported method: existing 404 behavior. Manifest allocation/serialization overflow: 500 `INTERNAL_ERROR`; output allocation failure: 503 `INTERNAL_ERROR`. No truncated success response is intentionally emitted. Builder budget is 4096 bytes plus a temporary 2048-byte schema document; serialized response must fit under 4096 bytes. Actual measured payload and memory are in the Phase 4 report; real heap/fragmentation needs board testing.

## Compatibility

The registry is the only code-to-driver lookup. Metadata lives next to the implementations and drives serialization; no separate hardcoded list of supported driver codes exists in the manifest. Unsupported drivers such as DHT22 are absent and unknown lookup returns null.

Existing `SensorReading`, measurement codec, queue/ACK and registration format are unchanged. Firmware version metadata changes to 1.1.0. DHT11 uses the existing library/cadence and preserves temperature [-40,80] and humidity [0,100] validation. Soil uses the existing calibration formula/clamping. GPIO4/D2 and A0 remain defaults; alternate digital pins allowed by validation still require wiring checks. Never infer a board's A0 voltage limit from the ADC integer range.

Pi's `gateway/backend/delivery.py` sends `temperature`, `humidity`, `soilMoisture` as `channelCode`. Backend `Features/DeviceIntegration/Services/SyncService.cs` resolves the exact channel code for that sensor node; it does not currently resolve these new uppercase measurement codes. A matching active SensorChannel must already exist. No Backend seed/channel/catalog is created by this endpoint. Driver catalog publication (Phase 5) and Pi manifest sync (Phase 6) are not implemented here.

## Adding a supported driver

1. Implement `ISensorDriver` under `src/drivers/<family>/`, including descriptor, validation, begin/read/log and health. Reject unsafe configuration before hardware access; leave unavailable fields NAN.
2. Register one owned instance in `DriverRegistry`; metadata is serialized from that instance. Do not publish a driver without its implementation. Keep supported and configured separate.
3. Add host tests with literal expected measurements, invalid input/configuration, disabled behavior and demo no-I/O. Stubs live under `tests/host/stubs` only. Test credentials there are fixtures and must never enter firmware.
4. Build both environments and run `python tests/run_host.py`; verify manifest size/capacity, RAM/Flash and existing protocol tests. Adding measurement fields or runtime instances requires the appropriate later phase, not an unreviewed wire change here.
5. Perform supervised physical acceptance before claiming hardware compatibility. The current automated results use fake DHT/GPIO and HTTP transport; no flash, serial or real Wi-Fi was exercised.

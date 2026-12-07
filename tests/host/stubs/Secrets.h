#pragma once
// Test-only fixtures: never put this directory on firmware include paths.
namespace Secrets {
constexpr char DEVICE_SECRET[] = "host-test-only-token";
constexpr char GATEWAY_TOKEN[] = "host-test-only-gateway";
}

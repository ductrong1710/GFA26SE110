#pragma once
#include <stddef.h>
// Deterministic host-only RNG boundary, never included by PlatformIO firmware.
inline int os_get_random(unsigned char* bytes, size_t length) {
    static unsigned counter = 0;
    for (size_t i=0;i<length;++i) bytes[i]=static_cast<unsigned char>(++counter);
    return 0;
}

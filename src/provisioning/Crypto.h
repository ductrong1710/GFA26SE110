#pragma once
#include <string>
#include <bearssl/bearssl.h>

namespace ProvisionCrypto {
inline std::string hex(const unsigned char* bytes) {
    static const char alphabet[] = "0123456789abcdef";
    std::string result(64, '0');
    for (size_t i = 0; i < 32; ++i) { result[2*i] = alphabet[bytes[i] >> 4]; result[2*i+1] = alphabet[bytes[i] & 15]; }
    return result;
}
inline std::string hash(const std::string& text) {
    br_sha256_context context; unsigned char digest[32];
    br_sha256_init(&context); br_sha256_update(&context, text.data(), text.size()); br_sha256_out(&context, digest);
    return hex(digest);
}
inline std::string sign(const std::string& key, const std::string& text) {
    br_hmac_key_context secret; br_hmac_context context; unsigned char digest[32];
    br_hmac_key_init(&secret, &br_sha256_vtable, key.data(), key.size()); br_hmac_init(&context, &secret, 32);
    br_hmac_update(&context, text.data(), text.size()); br_hmac_out(&context, digest);
    return hex(digest);
}
inline bool equal(const std::string& a, const std::string& b) {
    if (a.size() != b.size()) return false;
    unsigned char different = 0;
    for (size_t i = 0; i < a.size(); ++i) different |= static_cast<unsigned char>(a[i] ^ b[i]);
    return different == 0;
}
}

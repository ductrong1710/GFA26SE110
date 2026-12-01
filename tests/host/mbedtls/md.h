#pragma once
// Host-only independent crypto provider. Firmware uses ESP32's actual mbedTLS.
#include <windows.h>
#include <bcrypt.h>
#include <stddef.h>
typedef int mbedtls_md_info_t;
#define MBEDTLS_MD_SHA256 1
inline const mbedtls_md_info_t* mbedtls_md_info_from_type(int type) {
    static const int sha256=1; return type==1 ? &sha256 : nullptr;
}
inline int mbedtls_md_hmac(const mbedtls_md_info_t*,const unsigned char* key,size_t keySize,
                         const unsigned char* data,size_t size,unsigned char* digest) {
    BCRYPT_ALG_HANDLE algorithm=nullptr; BCRYPT_HASH_HANDLE hash=nullptr;
    NTSTATUS status=BCryptOpenAlgorithmProvider(&algorithm,BCRYPT_SHA256_ALGORITHM,nullptr,BCRYPT_ALG_HANDLE_HMAC_FLAG);
    if(status>=0) status=BCryptCreateHash(algorithm,&hash,nullptr,0,const_cast<PUCHAR>(key),ULONG(keySize),0);
    if(status>=0) status=BCryptHashData(hash,const_cast<PUCHAR>(data),ULONG(size),0);
    if(status>=0) status=BCryptFinishHash(hash,digest,32,0);
    if(hash) BCryptDestroyHash(hash);
    if(algorithm) BCryptCloseAlgorithmProvider(algorithm,0);
    return status>=0 ? 0 : -1;
}

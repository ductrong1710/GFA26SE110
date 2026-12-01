#pragma once
#include <stddef.h>
inline void esp_fill_random(void* dest,size_t size){unsigned char* p=static_cast<unsigned char*>(dest);for(size_t i=0;i<size;++i)p[i]=static_cast<unsigned char>(i+1);}

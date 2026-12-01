#pragma once
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <string>
#include <vector>
#include <deque>
class IPAddress {
    uint8_t bytes_[4]={};
public:
    bool fromString(const char* text) {
        unsigned a,b,c,d; char tail;
        if(sscanf(text,"%u.%u.%u.%u%c",&a,&b,&c,&d,&tail)!=4||a>255||b>255||c>255||d>255)return false;
        bytes_[0]=a;bytes_[1]=b;bytes_[2]=c;bytes_[3]=d;return true;
    }
    uint8_t operator[](unsigned i)const{return bytes_[i];}
    bool operator!=(const IPAddress& other)const{return memcmp(bytes_,other.bytes_,4)!=0;}
    std::string toString()const{return "192.168.4.2";}
};
struct Incoming {std::string data;IPAddress ip;uint16_t port;};
class WiFiUDP {
    std::string buffer_;
public:
    static std::vector<std::string> sent;
    static std::deque<Incoming> incoming;
    static bool failSend;
    bool begin(uint16_t){return true;}
    void stop(){incoming.clear();}
    int beginPacket(IPAddress,uint16_t){buffer_.clear();return !failSend;}
    size_t write(const uint8_t* bytes,size_t count){buffer_.append(reinterpret_cast<const char*>(bytes),count);return count;}
    int endPacket(){sent.push_back(buffer_);return 1;}
    int parsePacket(){return incoming.empty()?0:int(incoming.front().data.size());}
    IPAddress remoteIP(){return incoming.front().ip;}
    uint16_t remotePort(){return incoming.front().port;}
    void flush(){incoming.pop_front();}
    int read(uint8_t* bytes,size_t size){size_t n=incoming.front().data.size();if(n>size)n=size;memcpy(bytes,incoming.front().data.data(),n);incoming.pop_front();return int(n);}
};

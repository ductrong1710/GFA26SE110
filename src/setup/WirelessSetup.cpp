#include "setup/WirelessSetup.h"
#include "setup/SetupPortal.h"
#include "protocol/JsonSafety.h"
#include "provisioning/Crypto.h"
#include <ESP8266WiFi.h>
#ifdef ARDUINO_ARCH_ESP8266
#include <StackThunk.h>
#endif
extern "C" {
#include <user_interface.h>
}

// Only synchronous BearSSL operations run on the secondary stack. No Wi-Fi,
// flash, logging, allocations or yield from inside the thunk.
extern "C" bool smartfarmLinkMultiply(unsigned char* point, const unsigned char* secret, bool generate) {
    return generate ? br_ec_c25519_m15.mulgen(point,secret,32,BR_EC_curve25519)==32
                    : br_ec_c25519_m15.mul(point,32,secret,32,BR_EC_curve25519)!=0;
}
#ifdef ARDUINO_ARCH_ESP8266
make_stack_thunk(smartfarmLinkMultiply);
extern "C" bool thunk_smartfarmLinkMultiply(unsigned char*, const unsigned char*, bool);
#endif

namespace {
constexpr uint32_t windowMs = 240000;
bool multiply(unsigned char* point, const unsigned char* secret, bool generate) {
    // Core 3.1.2 allocates 6200 contiguous bytes and aborts on allocation
    // failure. Check fragmentation as well as the request's total heap limit.
    if (ESP.getMaxFreeBlockSize() < 6656) return false;
#ifdef ARDUINO_ARCH_ESP8266
    if (stack_thunk_get_refcnt() != 0) return false;
    stack_thunk_add_ref();
    const bool ok=thunk_smartfarmLinkMultiply(point,secret,generate);
    stack_thunk_repaint();
    stack_thunk_del_ref();
    return ok;
#else
    return smartfarmLinkMultiply(point,secret,generate);
#endif
}
// Fixed stage names only. Never print the request, LED sequence or key material.
void linkStage(const char* stage) {
#ifdef ARDUINO_ARCH_ESP8266
    Serial.printf("[LINK] %s stack=%u heap=%u\n", stage,
                  ESP.getFreeContStack(), ESP.getFreeHeap());
#else
    (void)stage;
#endif
}
bool decode(const char* str, unsigned char* dest, size_t size) {
    if (!str || strlen(str) != size * 2) return false;
    for (size_t i=0; i<size*2; ++i) {
        char c=str[i];
        if (!isxdigit(static_cast<unsigned char>(c))) return false;
        int value = c <= '9' ? c-'0' : (c | 32)-'a'+10;
        if (i%2) dest[i/2] |= value;
        else dest[i/2] = value << 4;
    }
    return true;
}
void clearBytes(unsigned char* p, size_t n) {
    volatile unsigned char* ptr=p;
    while (n--) *ptr++=0;
}
}

bool WirelessSetup::eligible() const {
    return settings_.state()==(transfer_ ? DeviceSettingsState::Ready : DeviceSettingsState::Missing);
}

bool WirelessSetup::beginTransfer(uint32_t reservedThrough) {
    if (active_ || settings_.state()!=DeviceSettingsState::Ready ||
        reservedThrough<settings_.get().sequenceFloor) return false;
    transfer_=true;
    floor_=reservedThrough;
    return begin();
}

bool WirelessSetup::begin() {
    if (!eligible()) return false;
    WiFi.mode(WIFI_AP);
    const IPAddress ip(192,168,8,1);
    char ssid[32];
    snprintf(ssid,sizeof(ssid),"SmartFarm-Link-%06X",ESP.getChipId());
    if (!WiFi.softAPConfig(ip,ip,IPAddress(255,255,255,0)) || !WiFi.softAP(ssid,nullptr,6)) {
        WiFi.softAPdisconnect(true);
        return false;
    }
    pinMode(LED_BUILTIN,OUTPUT);
    digitalWrite(LED_BUILTIN,HIGH);
    server_.collectHeaders("Host","Content-Type","Origin","Transfer-Encoding");
    server_.on("/link/begin",HTTP_POST,[this](){request(Idle);});
    server_.on("/link/reveal",HTTP_POST,[this](){request(Committed);});
    server_.on("/link/button",HTTP_POST,[this](){request(Compare);});
    server_.on("/link/save",HTTP_POST,[this](){request(Confirmed);});
    server_.onNotFound([this](){reject();});
    opened_=millis();
    active_=true;
    server_.begin();
    linkStage("ready");
    return true;
}

void WirelessSetup::stop() {
    server_.stop();
    WiFi.softAPdisconnect(true);
    active_=false;
    digitalWrite(LED_BUILTIN,HIGH);
    clearBytes(secret_,sizeof(secret_));
    clearBytes(keys_,sizeof(keys_));
}

void WirelessSetup::loop(bool pressed) {
    if (!active_) return;
    if (millis()-opened_ >= SetupPortal::LIFETIME_MS || state_==Closed ||
        (state_!=Idle && millis()-started_ >= windowMs)) { stop(); return; }
    if (state_==Compare) blink(pressed);
    server_.handleClient();
}

void WirelessSetup::blink(bool pressed) {
    // Seven groups, 200 ms on, 250 ms off. A longer break separates repetitions.
    uint32_t elapsed=millis()-display_;
    uint32_t offset=0;
    bool light=false;
    for (auto count : digits_) {
        if (elapsed>=offset && elapsed-offset<450U*count)
            light=(elapsed-offset)%450<200;
        offset+=450U*count+900;
    }
    if (elapsed>=offset) armed_=true;
    if (elapsed>=offset+3000) display_=millis();
    digitalWrite(LED_BUILTIN,light ? LOW : HIGH);
    if (!armed_) return;
    if (pressed && !down_) { down_=true; pressed_=millis(); }
    if (!pressed && down_) {
        down_=false;
        if (millis()-pressed_>=80 && millis()-pressed_<2000) {
            state_=Confirmed;
            digitalWrite(LED_BUILTIN,HIGH);
        }
    }
}

bool WirelessSetup::derive(unsigned char peer[32]) {
    if (!ProvisionCrypto::equal(ProvisionCrypto::hash(std::string(reinterpret_cast<char*>(peer),32)),commitment_))
        return false;
    const auto id=ESP.getChipId();
    const unsigned char chip[]={uint8_t(id>>16),uint8_t(id>>8),uint8_t(id)};
    br_sha256_context hash;
    br_sha256_init(&hash);
    br_sha256_update(&hash,session_,16);
    br_sha256_update(&hash,chip,3);
    br_sha256_update(&hash,peer,32);
    br_sha256_update(&hash,pub_,32);
    br_sha256_out(&hash,salt_);
    linkStage("exchange");
    if (!multiply(peer,secret_,false)) return false;
    clearBytes(secret_,sizeof(secret_));
    unsigned char nonzero=0;
    for(int i=0;i<32;++i) nonzero|=peer[i];
    if (!nonzero) return false;
    linkStage("derive");
    br_hkdf_context ctx;
    br_hkdf_init(&ctx,&br_sha256_vtable,salt_,32);
    br_hkdf_inject(&ctx,peer,32);
    br_hkdf_flip(&ctx);
    const char info[]="SmartFarm-Link-v1";
    if (br_hkdf_produce(&ctx,info,sizeof(info)-1,keys_,sizeof(keys_))!=sizeof(keys_)) return false;
    uint32_t value=0;
    for(int i=96;i<100;++i) value=(value<<8)|keys_[i];
    for(auto& digit: digits_) { digit=1+value%5; value/=5; }
    return true;
}

namespace {
std::string identity(const DeviceSettingsData& d) {
    return d.deviceCode+"\n"+std::to_string(d.nodeId)+"\n"+std::to_string(d.farmId)+"\n"+std::to_string(d.zoneId);
}
}

std::string WirelessSetup::boardProof() const {
    char chip[8];
    snprintf(chip,sizeof(chip),"%06X",ESP.getChipId());
    const auto& old=settings_.get();
    return ProvisionCrypto::sign(old.provisioningSecret,
        "TRANSFER-BOARD-v1\n"+sessionText_+"\n"+chip+"\n"+ProvisionCrypto::hex(salt_)+"\n"+identity(old));
}

bool WirelessSetup::commit(DeviceSettingsData& next, const char* permit) {
    if (!transfer_) return !permit && !settings_.save(next);
    const auto& old=settings_.get();
    if (!permit || strlen(permit)!=64 || old.deviceSecret==next.deviceSecret ||
        old.provisioningSecret==next.provisioningSecret) return false;
    const auto expected=ProvisionCrypto::sign(old.provisioningSecret,
        "TRANSFER-SAVE-v1\n"+boardProof()+"\n"+identity(next)+"\n"+next.gatewaySsid+"\n"+
        next.gatewayPassword+"\n"+next.gatewayBaseUrl+"\n"+next.deviceSecret+"\n"+next.provisioningSecret);
    if (!ProvisionCrypto::equal(expected,permit)) return false;
    next.storageNode=next.nodeId;
    next.sequenceFloor=floor_;
    return !settings_.reassign(next);
}

// Release the BearSSL stack frame before JSON validation, HMAC and flash readback.
__attribute__((noinline)) bool WirelessSetup::decrypt(unsigned char* message, size_t length) {
    br_aes_ct_ctr_keys aes;
    br_aes_ct_ctr_init(&aes,keys_,32);
    br_gcm_context gcm;
    const unsigned char iv[12]={}; // one message per ephemeral exchange
    br_gcm_init(&gcm,&aes.vtable,br_ghash_ctmul32);
    br_gcm_reset(&gcm,iv,sizeof(iv));
    br_gcm_aad_inject(&gcm,salt_,32);
    br_gcm_flip(&gcm);
    br_gcm_run(&gcm,0,message,length);
    return br_gcm_check_tag(&gcm,message+length);
}

bool WirelessSetup::apply(unsigned char* message, size_t length) {
    if (length<=16 || !eligible() || !decrypt(message,length-16)) return false;
    length-=16;
    DynamicJsonDocument doc(3072);
    DeviceSettingsData value;
    return JsonSafety::parse(reinterpret_cast<char*>(message),length,doc) &&
        doc["schemaVersion"].is<int>() && doc["schemaVersion"].as<int>()==1 &&
        SetupPortal::readFields(doc,value) && !DeviceSettings::validate(value) &&
        doc.size()==(transfer_ ? 11U : 10U) && commit(value,doc["transferPermit"].as<const char*>());
}

void WirelessSetup::reply(const char* field,const unsigned char* bytes) {
    server_.sendHeader("Cache-Control","no-store");
    std::string out="{}";
    if (field) out=std::string("{\"")+field+"\":\""+ProvisionCrypto::hex(bytes)+"\"}";
    if (transfer_ && field && strcmp(field,"proof")==0) {
        out.pop_back();
        out+=",\"boardProof\":\""+boardProof()+"\"}";
    }
    server_.send(200,"application/json",out.c_str());
}
void WirelessSetup::reject() {
    linkStage("rejected");
    server_.send(409,"application/json","{}");
}

void WirelessSetup::request(State step) {
    if (!active_ || !eligible() ||
        (state_!=step && !(step==Compare && state_==Confirmed)) ||
        server_.client().localIP()!=WiFi.softAPIP() || server_.header("Host")!="192.168.8.1" ||
        server_.header("Origin").length() || server_.header("Content-Type")!="application/json" ||
        server_.hasHeader("Transfer-Encoding") || ESP.getFreeHeap()<18000 ||
        millis()-opened_>=SetupPortal::LIFETIME_MS || (state_!=Idle && millis()-started_>=windowMs))
        return reject();
    const String raw=server_.arg("plain");
    if (raw.length()>Config::MAX_SETUP_BODY_BYTES || ESP.getFreeHeap()<18000+3*raw.length()) return reject();
    DynamicJsonDocument doc(256+raw.length());
    if (!SetupPortal::parseBody(raw,doc)) return reject();
    if (step==Idle) {
        linkStage("begin");
        unsigned char checked[32];
        if (!decode(doc["session"],session_,16) || !decode(doc["commit"],checked,32) ||
            os_get_random(secret_,32)!=0) return reject();
        if (transfer_) sessionText_=doc["session"].as<const char*>();
        commitment_=ProvisionCrypto::hex(checked);
        if (!multiply(pub_,secret_,true)) {
            clearBytes(secret_,sizeof(secret_));
            return reject();
        }
        state_=Committed;
        started_=millis();
        linkStage("committed");
        return reply("public",pub_);
    }
    if (step==Committed) {
        linkStage("reveal");
        unsigned char peer[32];
        state_=Closed;
        if (!decode(doc["public"],peer,32) || !derive(peer)) return reject();
        display_=millis();
        state_=Compare;
        linkStage("compare");
        return reply(nullptr,nullptr);
    }
    if (step==Compare) return reply(state_==Confirmed ? "proof" : nullptr, keys_+32);
    state_=Closed;
    const char* ciphertext=doc["sealed"];
    if (!ciphertext || strlen(ciphertext)<=32 || strlen(ciphertext)%2) return reject();
    const auto size=strlen(ciphertext)/2;
    std::string data(size,'\0');
    auto bytes=reinterpret_cast<unsigned char*>(&data[0]);
    if (!decode(ciphertext,bytes,size) || !apply(bytes,size)) return reject();
    state_=Saved;
    linkStage("saved");
    reply("receipt",keys_+64);
}

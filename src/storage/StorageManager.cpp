#include "storage/StorageManager.h"
#include <LittleFS.h>
#include "Logger.h"
bool StorageManager::begin() {
    LittleFSConfig options;
    options.setAutoFormat(false);
    LittleFS.setConfig(options);
    healthy_ = LittleFS.begin();
    Logger::log(healthy_ ? "NODE" : "ERROR", healthy_ ? "LittleFS mounted" : "LittleFS mount failed; partition preserved, offline preparation required");
    return healthy_;
}

ReadResult StorageManager::read(const char* path, char* bytes, size_t capacity, size_t& length) {
    length = 0;
    if (!healthy_) return ReadResult::Error;
    if (!LittleFS.exists(path)) return ReadResult::Missing;
    File file = LittleFS.open(path,"r");
    if (!file || file.isDirectory() || file.size() > capacity) { healthy_ = false; return ReadResult::Error; }
    const size_t expected = file.size();
    length = file.readBytes(bytes,expected); file.close();
    if (length != expected) { healthy_ = false; return ReadResult::Error; }
    return ReadResult::Ok;
}
static bool ensureDirectories(const char* path) {
    for (const char* p = path + 1; *p; ++p) {
        if (*p != '/') continue;
        const String dir = String(path).substring(0,p - path);
        if (!LittleFS.exists(dir) && !LittleFS.mkdir(dir)) return false;
    }
    return true;
}
bool StorageManager::writeAtomic(const char* path, const char* bytes, size_t length) {
    if (!healthy_) return false;
    if (!ensureDirectories(path)) {
        healthy_ = false; return false;
    }
    const String temp = String(path) + ".tmp";
    File file = LittleFS.open(temp,"w");
    if (!file) { healthy_ = false; return false; }
    const size_t written = file.write(reinterpret_cast<const uint8_t*>(bytes),length);
    file.flush(); file.close();
    Serial.printf("[STORAGE] Free stack watermark: %u bytes\n", ESP.getFreeContStack());
    // ESP8266 File::flush/close return void. Re-open and verify before publishing.
    file = LittleFS.open(temp,"r");
    bool valid = written == length && file && file.size() == length;
    char block[64]; size_t offset = 0;
    while (valid && offset < length) {
        const size_t n = std::min(sizeof(block),length - offset);
        valid = file.readBytes(block,n) == n && memcmp(block,bytes + offset,n) == 0;
        offset += n; yield();
    }
    file.close();
    if (!valid || !LittleFS.rename(temp,path)) { healthy_ = false; return false; }
    return true;
}
bool StorageManager::rename(const char* from, const char* to) {
    if (healthy_ && !ensureDirectories(to)) {
        healthy_ = false; return false;
    }
    if (!healthy_ || LittleFS.exists(to) || !LittleFS.rename(from,to)) { healthy_ = false; return false; }
    return true;
}
bool StorageManager::remove(const char* path) {
    if (!healthy_ || !LittleFS.remove(path)) { healthy_ = false; return false; }
    return true;
}
bool StorageManager::visit(const char* directory, Visitor visitor, void* context) {
    if (!healthy_) return false;
    Dir dir = LittleFS.openDir(directory);
    while (dir.next()) {
        const String path = String(directory) + "/" + dir.fileName();
        if (dir.isDirectory() || !visitor(path.c_str(),context)) return false;
        yield();
    }
    return true;
}
size_t StorageManager::freeBytes() {
    FSInfo info;
    if (!healthy_ || !LittleFS.info(info)) return 0;
    return info.totalBytes - info.usedBytes;
}
void StorageManager::idle() { yield(); }

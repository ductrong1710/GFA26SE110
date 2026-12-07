#pragma once
#include "Arduino.h"
#include <functional>
#include <map>
enum HTTPMethod { HTTP_GET, HTTP_POST, HTTP_PUT };
class ESP8266WebServer {
public:
    static ESP8266WebServer* instance;
    explicit ESP8266WebServer(uint16_t) { instance = this; }
    template<class... Args> void collectHeaders(Args...) {}
    void on(const char* path, HTTPMethod method, std::function<void()> handler) {
        routes_[{path, method}] = handler;
    }
    void onNotFound(std::function<void()> handler) { missing_ = handler; }
    void begin() {}
    void handleClient() {}
    String header(const char* name) const { const auto it = headers.find(name); return it == headers.end() ? "" : it->second; }
    bool hasHeader(const char* name) const { return headers.count(name); }
    String arg(const char* name) const { const auto it = args.find(name); return it == args.end() ? "" : it->second; }
    bool hasArg(const char* name) const { return args.count(name); }
    void send(int code, const char*, const String& payload) { status = code; response = payload; }
    void sendHeader(const char* name, const char* value) { responseHeaders[name] = value; }
    void setContentLength(size_t) {}
    void sendContent(const String& payload) { response += payload; }
    struct Client { void stop() {} };
    Client client() { return {}; }
    void request(const char* path, HTTPMethod method = HTTP_GET) {
        status = 0; response.clear(); responseHeaders.clear();
        const auto it = routes_.find({path, method});
        if (it == routes_.end()) missing_(); else it->second();
    }
    std::map<std::string, String> headers, args, responseHeaders;
    int status = 0;
    String response;
private:
    std::map<std::pair<std::string, HTTPMethod>, std::function<void()>> routes_;
    std::function<void()> missing_;
};

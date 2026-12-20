#pragma once
#include "storage/RecordStore.h"
#include <string>

// The atomic settings commit selects the namespace on next boot. Never move,
// overwrite or ACK the previous deployment's records while changing identity.
class DeploymentStore final : public RecordStore {
    RecordStore& disk_;
    std::string prefix_;
    struct Visit { size_t skip; Visitor fn; void* ctx; };
    static bool relative(const char* path, void* ptr) {
        auto& v = *static_cast<Visit*>(ptr);
        return v.fn(path + v.skip,v.ctx);
    }
public:
    explicit DeploymentStore(RecordStore& disk) : disk_(disk) {}
    void selectNode(int node) { prefix_ = node ? "/deployment-" + std::to_string(node) : ""; }
    ReadResult read(const char* path,char* out,size_t cap,size_t& size) override {
        return disk_.read((prefix_ + path).c_str(),out,cap,size);
    }
    bool writeAtomic(const char* path,const char* bytes,size_t length) override {
        return disk_.writeAtomic((prefix_ + path).c_str(),bytes,length);
    }
    bool rename(const char* from,const char* to) override {
        return disk_.rename((prefix_ + from).c_str(),(prefix_ + to).c_str());
    }
    bool remove(const char* path) override { return disk_.remove((prefix_ + path).c_str()); }
    bool visit(const char* dir,Visitor fn,void* ctx) override {
        Visit v{prefix_.size(),fn,ctx};
        return disk_.visit((prefix_ + dir).c_str(),relative,&v);
    }
    size_t freeBytes() override { return disk_.freeBytes(); }
    void idle() override { disk_.idle(); }
};

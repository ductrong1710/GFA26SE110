#include "storage/MeasurementQueue.h"
#include "MemoryStore.h"
#include <assert.h>
#include <stdio.h>
int main() {
    MemoryStore fs;
    MeasurementQueue q(fs);
    assert(q.begin());
    Measurement first;
    first.reading.temperature = 30.2f;
    assert(q.append(first) == SaveResult::Saved && first.sequence == 1);
    assert(q.pendingCount() == 1);
    Measurement read;
    assert(q.readAt(0,read) && read.sequence == 1);
    assert(read.reading.temperature == 30.2f && isnan(read.reading.lightIntensity));
    assert(q.readAt(0,read) && q.pendingCount() == 1); // GET must not ACK.
    MeasurementQueue reboot(fs);
    assert(reboot.begin() && reboot.pendingCount() == 1);
    Measurement next;
    assert(reboot.append(next) == SaveResult::Saved && next.sequence == 65);
    assert(reboot.sequenceCursor() == 65 && reboot.firstAfter(1) == 1 && reboot.firstAfter(64) == 1);
    assert(reboot.acknowledge("SENSOR-001-1") == AckResult::Acked);
    assert(reboot.firstAfter(1) == 0 && reboot.firstAfter(65) == 1);
    assert(reboot.pendingCount() == 1);
    assert(reboot.acknowledge("SENSOR-001-1") == AckResult::NotPending);
    assert(reboot.acknowledge("OTHER-65") == AckResult::NotPending);
    assert(reboot.acknowledge("SENSOR-001-065") == AckResult::NotPending);
    assert(reboot.acknowledge("SENSOR-001-4294967361") == AckResult::NotPending);
    assert(reboot.acknowledge("SENSOR-001-65x") == AckResult::NotPending);
    assert(reboot.acknowledge("SENSOR-001--65") == AckResult::NotPending);
    assert(reboot.acknowledge("SENSOR-001-999") == AckResult::NotPending);
    fs.failRename = true;
    assert(reboot.acknowledge("SENSOR-001-65") == AckResult::Error);
    MeasurementQueue lostAck(fs);
    assert(lostAck.begin() && lostAck.pendingCount() == 1);
    fs.failRename = false;
    assert(lostAck.acknowledge("SENSOR-001-65") == AckResult::Acked);
    MeasurementQueue ackReboot(fs);
    assert(ackReboot.begin() && ackReboot.pendingCount() == 0);
    for (size_t i = 0; i < Config::MAX_LOCAL_RECORDS; ++i) assert(ackReboot.append(next) == SaveResult::Saved);
    assert(ackReboot.append(next) == SaveResult::Full);
    assert(ackReboot.pendingCount() == Config::MAX_LOCAL_RECORDS);
    MemoryStore broken;
    MeasurementQueue failed(broken);
    assert(failed.begin());
    broken.failWrite = true;
    assert(failed.append(next) == SaveResult::Error && failed.pendingCount() == 0);
    MemoryStore low;
    MeasurementQueue full(low); assert(full.begin()); low.available = 0;
    assert(full.append(next) == SaveResult::Full && full.pendingCount() == 0);
    MemoryStore interrupted;
    MeasurementQueue beforeCut(interrupted); assert(beforeCut.begin());
    assert(beforeCut.append(next) == SaveResult::Saved);
    interrupted.files["/pending/0000000002.rec.tmp"] = "torn write";
    MeasurementQueue afterCut(interrupted); assert(afterCut.begin());
    afterCut.update();
    assert(!interrupted.files.count("/pending/0000000002.rec.tmp"));
    assert(afterCut.pendingCount() == 1 && afterCut.readAt(0,read) && read.sequence == 1);
    // Repeat interrupted writes with distinct reserved sequence IDs, then cleanup.
    interrupted.files["/pending/0000000066.rec.tmp"] = "interrupted";
    interrupted.files["/pending/0000000129.rec.tmp"] = "interrupted";
    MeasurementQueue repeatedCut(interrupted); assert(repeatedCut.begin());
    repeatedCut.update(); repeatedCut.update();
    assert(!interrupted.files.count("/pending/0000000066.rec.tmp"));
    assert(!interrupted.files.count("/pending/0000000129.rec.tmp"));
    assert(repeatedCut.pendingCount() == 1);
    interrupted.files["/pending/0000000001.rec"][12] ^= 1;
    MeasurementQueue corruptRecord(interrupted); assert(!corruptRecord.begin());
    MemoryStore exhausted;
    exhausted.files["/sequence0"] = "2539b297\n{\"deviceCode\":\"SENSOR-001\",\"high\":4294967294}";
    exhausted.files["/sequence1"] = exhausted.files["/sequence0"];
    MeasurementQueue endOfSequence(exhausted); assert(endOfSequence.begin());
    assert(endOfSequence.append(next) == SaveResult::Saved && next.sequence == UINT32_MAX);
    assert(endOfSequence.append(next) == SaveResult::SequenceExhausted);
    MeasurementQueue exhaustedReboot(exhausted); assert(exhaustedReboot.begin());
    assert(exhaustedReboot.append(next) == SaveResult::SequenceExhausted);
    MemoryStore missingMetadata;
    MeasurementQueue initialized(missingMetadata); assert(initialized.begin());
    assert(initialized.append(next) == SaveResult::Saved);
    assert(initialized.acknowledge("SENSOR-001-1") == AckResult::Acked);
    initialized.update();
    MemoryStore oneMissing = missingMetadata;
    oneMissing.files.erase("/sequence1");
    MeasurementQueue lostNewest(oneMissing); assert(!lostNewest.begin());
    missingMetadata.files.erase("/sequence0"); missingMetadata.files.erase("/sequence1");
    MeasurementQueue lostMetadata(missingMetadata); assert(!lostMetadata.begin());
    // Corrupt committed metadata must never reset sequence and reuse identity.
    fs.files["/sequence0"] = "corrupt";
    MeasurementQueue corrupt(fs); assert(!corrupt.begin());
    MemoryStore ordered;
    MeasurementQueue backlog(ordered);
    assert(backlog.begin());
    for (int i = 0; i < 7; ++i) assert(backlog.append(first) == SaveResult::Saved);
    assert(backlog.acknowledge("SENSOR-001-4") == AckResult::Acked);
    assert(backlog.acknowledge("SENSOR-001-7") == AckResult::Acked);
    assert(backlog.acknowledge("SENSOR-001-4") == AckResult::NotPending);
    assert(backlog.pendingCount() == 5 && backlog.firstAfter(4) == 3);
    assert(backlog.readAt(3, read) && read.sequence == 5);
    MemoryStore packed;
    MeasurementQueue compact(packed);
    assert(compact.begin());
    Measurement multi;
    multi.schemaVersion = 2; multi.configurationId = 12; multi.configurationVersion = 5;
    memset(multi.configurationHash, 'a', 64);
    multi.measurementCount = 5; multi.measuredAt = 1796392800; multi.timeSynced = true;
    for (unsigned i = 0; i < 5; ++i) {
        auto& p = multi.measurements[i];
        snprintf(p.sensorInstanceCode, 65, "SENSOR-%u", i/2);
        snprintf(p.channelCode, 65, "channel%u", i);
        p.value = i == 3 ? NAN : 25.3f + i;
    }
    for (size_t i = 0; i < Config::MAX_LOCAL_RECORDS; ++i) {
        multi.uptimeMs = i * 60000;
        assert(compact.append(multi) == SaveResult::Saved);
    }
    assert(compact.append(multi) == SaveResult::Full);
    auto bytes = packed.files.at("/pending/0000000001.rec").size();
    assert(bytes <= 64);
    for (const auto& file : packed.files)
        if (file.first.find("/pending/") == 0) assert(file.second.size() <= 64);
    printf("Compact five-channel frame: %u bytes; shared layout: %u bytes\n",
        unsigned(bytes), unsigned(packed.files.at("/layouts/0000000012.map").size()));
    MeasurementQueue restored(packed);
    assert(restored.begin() && restored.pendingCount() == Config::MAX_LOCAL_RECORDS);
    assert(restored.readAt(Config::MAX_LOCAL_RECORDS-1, read) && read.measurementCount == 5);
    assert(isnan(read.measurements[3].value) && read.measurements[4].value == multi.measurements[4].value);
    assert(restored.assignSequence(read) == SaveResult::Saved && restored.pendingCount() == Config::MAX_LOCAL_RECORDS);
    assert(restored.acknowledge("SENSOR-001-1") == AckResult::Acked);
    restored.update();
    assert(restored.readAt(0,read) && read.sequence == 2);
    auto torn = packed;
    torn.files.at("/pending/0000000002.rec")[10] ^= 1;
    MeasurementQueue damaged(torn); assert(!damaged.begin());
    packed.files.at("/layouts/0000000012.map")[12] ^= 1;
    MeasurementQueue badLayout(packed);
    assert(!badLayout.begin() && packed.files.count("/pending/0000000002.rec"));
    // Exact pre-compaction JSON + CRC, followed by new v2 storage in the same queue.
    MemoryStore legacy;
    MeasurementQueue old(legacy); assert(old.begin() && old.append(first) == SaveResult::Saved);
    legacy.files["/pending/0000000001.rec"] = "bca16162\n" R"({"recordId":"SENSOR-001-1","deviceCode":"SENSOR-001","sequence":1,"measuredAt":1796392800,"timeSynced":true,"uptimeMs":120,"state":"PENDING","schemaVersion":2,"configurationId":7,"configurationVersion":1,"configurationHash":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","measurements":[{"sensorInstanceCode":"OLD","channelCode":"old","value":42,"qualityStatus":"VALID"}]})";
    auto previous = legacy.files.at("/pending/0000000001.rec");
    MeasurementQueue mixed(legacy); assert(mixed.begin());
    assert(mixed.append(multi) == SaveResult::Saved);
    MeasurementQueue mixedBoot(legacy); assert(mixedBoot.begin() && mixedBoot.pendingCount() == 2);
    assert(mixedBoot.readAt(0,read) && read.configurationId == 7 && !strcmp(read.measurements[0].sensorInstanceCode, "OLD"));
    assert(mixedBoot.readAt(1,read) && read.configurationId == 12 && read.measurementCount == 5);
    assert(legacy.files.at("/pending/0000000001.rec") == previous);
    puts("queue_test: passed");
}

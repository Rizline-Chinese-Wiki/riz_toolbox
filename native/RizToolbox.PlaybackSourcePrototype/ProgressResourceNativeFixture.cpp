// Owned native helper checks, optionally with the actual SingleReturn helper.
// This executable loads no game image or game code.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include "PlaybackSourceContext.h"
#include "../PlaybackInitialization.h"
#include "../PlaybackLogicalHandoff.h"
#include "../RizToolbox.SingleReturnPrototype/SingleReturnContext.h"
extern "C" {
void __cdecl ResourceClipLeaf(void*, void*, void*);
void __cdecl ResourceSetClipTarget(void*, void*, void*);
void __cdecl ResourceLowerPitchTarget(void*, float);
void __cdecl ResourceEnginePitchTarget(void*, float);
void __cdecl ResourceScheduledOriginal(void*, double, void*);
void __cdecl ResourceResumeSite(void*, float, void*);
void __cdecl ResourceResumeTarget(void*, float, void*);
void __cdecl ResourceResumeLeavesOriginal(void*, float, void*);
void __cdecl ResourceStopTarget(void*, void*);
void __cdecl ResourceTimeTarget(void*, float, void*);
void __cdecl ResourcePitchTarget(void*, float, void*);
void __cdecl ResourceScheduleTarget(void*, double, void*);
void __cdecl ResourceTimeOriginal(void*, float, void*);
void __cdecl ResourcePitchOriginal(void*, float, void*);
void __cdecl ResourceLowerPitchThunk(void*, float);
std::uint8_t __cdecl ResourceStartOriginal(void*, void*);
extern const unsigned char ResourceClipReturned;
extern const unsigned char ResourceEnginePitchReturned;
extern const unsigned char ResourceScheduledEngineReturned;
extern const unsigned char ResourceResumeReturned;
extern const unsigned char ResourceStopReturned, ResourceTimeReturned, ResourcePitchReturned, ResourceScheduleReturned;
void* ResourceSetClipEntry{};
void* ResourceEnginePitchEntry{};
void* ResourceResumeEntry{};
void* ResourceResumeProgress{};
void* ResourceStopEntry{}; void* ResourceTimeEntry{}; void* ResourcePitchEntry{};
void* ResourceLowerTimeEntry{}; void* ResourceLowerPitchEntry{}; void* ResourceScheduleEntry{};
std::uint32_t ResourceResumeLeafMode{}, ResourceResumePitchBits{0x3f800000u};
std::uint32_t ResourceClipMode{};
}
namespace {
unsigned checks{}, failures{};
#define CHECK(x) do { ++checks; if (!(x)) { ++failures; std::printf("FAIL %d %s\n", __LINE__, #x); } } while (0)
struct Audio { void* Class; void* Clip; void* Native; float Pitch; };
struct Player { void* Class; void* Monitor; Audio* Source; };
struct Reference { void* Clip; unsigned Calls; };
struct Progress { void* Class; void* Monitor; unsigned char Padding[24]; Audio* Source; Reference* Clip; Player* MusicPlayer; };
struct Start { void* Class; void* Monitor; int State; int Reserved; void* Current; Progress* Host; };
static_assert(offsetof(Progress, Clip) == 0x30 && offsetof(Progress, MusicPlayer) == 0x38);
static_assert(offsetof(Start, Host) == 0x20);
int audioClass{}, playerClass{}, progressClass{}, startClass{}, otherClass{}, clipA{}, clipB{};
Audio audio{&audioClass, &clipA, nullptr, 1.0f};
Player player{&playerClass, nullptr, &audio};
Reference referenceA{&clipA, 0}, referenceB{&clipB, 0};
Progress progress{&progressClass, nullptr, {}, &audio, &referenceA, &player};
Progress foreign{&progressClass, nullptr, {}, &audio, &referenceA, &player};
Progress unrelated{&otherClass, nullptr, {}, &audio, &referenceA, &player};
Start start{&startClass, nullptr, 0, 0, nullptr, &progress};
int destinationClipClass{};
struct FixtureClip { void* Class; void* Monitor; void* Native; };
int destinationSourceId{11}, replacementSourceId{12}, destinationClipId{21}, otherDestinationClipId{22};
FixtureClip destinationClip{&destinationClipClass, nullptr, &destinationClipId};
FixtureClip otherDestinationClip{&destinationClipClass, nullptr, &otherDestinationClipId};
Audio destinationAudio{&audioClass, nullptr, &destinationSourceId, 1.0f};
Audio replacementDestinationAudio{&audioClass, nullptr, &replacementSourceId, 1.0f};
Player destinationPlayer{&playerClass, nullptr, &destinationAudio};
Reference destinationReference{&destinationClip, 0};
Progress destination{&progressClass, nullptr, {}, &destinationAudio, &destinationReference, &destinationPlayer};
Start destinationStart{&startClass, nullptr, 0, 0, nullptr, &destination};
void* destinationReceipt{};
bool destinationMode{}, destinationReentry{}, destinationWithoutTicket{};
bool destinationEnginePitch{};
bool replaceDestinationSource{}, throwDestinationClip{};
int lateWrapperClass{}, lateAssetClass{};
struct LateAsset {
    void* Class;
    unsigned char Prefix[0x10];
    std::int32_t RefCount;
    unsigned char Middle[0x1c];
    FixtureClip* Clip;
    unsigned char Tail[8];
    std::uint8_t Done, Failed;
};
struct LateWrapper { void* Class; void* Monitor; LateAsset* Asset; std::uint8_t Released; };
static_assert(offsetof(LateAsset, RefCount) == 0x18 && offsetof(LateAsset, Clip) == 0x38 && offsetof(LateAsset, Done) == 0x48);
static_assert(offsetof(LateWrapper, Asset) == 0x10 && offsetof(LateWrapper, Released) == 0x18);
LateAsset lateAsset{&lateAssetClass, {}, 1, {}, nullptr, {}, 0, 0};
LateAsset otherLateAsset{&lateAssetClass, {}, 1, {}, &destinationClip, {}, 1, 0};
LateWrapper lateWrapper{&lateWrapperClass, nullptr, &lateAsset, 0};
bool lateMode{}, skipLateBind{}, wrongLateClip{}, replaceBeforeLateBind{}, replaceClipInOriginal{}, changeClipBackingInOriginal{};
bool releaseLateInOriginal{};
bool lateBound{};
decltype(&RtPlaybackSourceBindLateDestinationClipV1) bindLateClip;
decltype(&RtPlaybackSourceReadDestinationInitializerV1) readDestination;
using RefEntry = void(__cdecl*)(void*, void*, void*);
using BoolEntry = void(__cdecl*)(void*, unsigned char, void*);
using StartEntry = std::uint8_t(__cdecl*)(void*, void*);
using PitchEntry = void(__cdecl*)(void*, float, void*);
using EnginePitchEntry = void(__cdecl*)(void*, float);
using ScheduledEntry = void(__cdecl*)(void*, double, void*);
using BindGate = void*(__cdecl*)(void*, RizLogicalCommit, void*);
using LogicalAction = std::uint32_t(__cdecl*)(void*, std::uint32_t, void*);
using ConfigureInitialization = int(__cdecl*)(void*, void*);
using ReadInitialization = int(__cdecl*)(void*, RizPlaybackInitializationInfoV2*);
using BeginCapture = std::uint32_t(__cdecl*)(void*, void*, void*);
HMODULE library{}, singleLibrary{};
void* owner{}; void* gate{}; void* progressReceipt{}; void* hostReceipt{}; void* playerReceipt{};
void* futureTicket{}; void* initializationTicket{};
RefEntry clipEntry{}; BoolEntry playEntry{}; StartEntry startEntry{}; PitchEntry pitchEntry{};
EnginePitchEntry enginePitchEntry{};
ScheduledEntry scheduledEntry{};
decltype(&RtPlaybackSourceCaptureCompletedInitializerV3) captureWriterEvidence{};
bool writerThrows{}, writerObserverReentry{};
unsigned writerCalls{};
bool destinationWriterMode{};
bool destinationResumeMode{}, resumeWrites{}, resumeThrows{}, resumeChangesGraph{}, resumeReenters{};
bool destinationResumeLeafMode{}, stopThrows{}, timeObserverWrites{};
bool destinationResumeHandoffMode{}, allowDestinationResumeHandoff{};
RizLogicalSourceSnapshot destinationResumeHandoffCut{};
unsigned stopCalls{}, timeCalls{};
float actualTime{};
unsigned resumeCalls{};
RtPlaybackSourceFrame unjournaledWriter{};
decltype(&RtPlaybackSourceConfigure) configure;
decltype(&RtPlaybackSourceSetArmed) setArmed;
decltype(&RtPlaybackSourceReadOwner) readOwner;
decltype(&RtPlaybackSourceReadCurrent) readCurrent;
decltype(&RtPlaybackSourceVerifyCurrent) verifyCurrent;
decltype(&RtPlaybackSourceReadReceipt) readReceipt;
decltype(&RtPlaybackSourceReleaseReceipt) releaseReceipt;
decltype(&RtPlaybackSourceReadProgressResource) readResource;
decltype(&RtPlaybackSourceStageProgressResource) stageResource;
decltype(&RtPlaybackSourceReadProgressResourceTicket) readTicket;
decltype(&RtPlaybackSourceBindInitializationResource) bindResource;
decltype(&RtPlaybackSourceRetireProgressResource) retireResource;
decltype(&RtPlaybackSourceStagePlayerWatch) stagePlayer;
decltype(&RtPlaybackSourceReadPlayerWatch) readPlayer;
decltype(&RtPlaybackSourceRetirePlayerWatch) retirePlayer;
decltype(&RtPlaybackSourceStageProgressWatch) stageProgress;
decltype(&RtPlaybackSourceReadProgressWatch) readProgress;
decltype(&RtPlaybackSourceRetireProgressWatch) retireProgress;
decltype(&RtPlaybackSourceRetryResourceInitialization) retryResource;
ReadInitialization readInitialization;
BeginCapture beginCapture;
BeginCapture beginHandoff;
LogicalAction logicalAction;
unsigned barriers{}, observed{}, returned{}, abnormal{}, setClips{}, pitches{};
unsigned startCallbacks{}, resourceCallbacks{}, commitCalls{};
unsigned retryAttempts{}, retryAccepted{}, staleRejections{}, pendingReplacements{}, unknownRootRefusals{}, inFlightRetryRejections{};
unsigned withdrawRetired{}, withdrawInFlightRejections{};
std::uint64_t priorOrdinal{}, freshOrdinal{};
std::uint64_t expectedRetryInitializer{};
void* retryPriorForCallback{};
std::uint32_t retryActionForCallback{12};
bool rejectRetryCommit{};
void* lastField{}; void* lastValue{}; void* lastMethod{};
bool throwBarrier{}, bindOnStart{}, interruptStart{}, nestedPlay{}, nestedForeignChild{}, nestedForeignThrow{};
bool withdrawDuringStart{};
bool responsibilityChecks{};
unsigned responsibilityBefore{}, responsibilityReturned{}, responsibilityReceipts{}, responsibilityNoJournal{};
unsigned responsibilityTlsChecks{}, responsibilityWorkerReceipts{}, responsibilityAllocationFailures{};
std::uint64_t lastObservedToken{};
std::uint64_t playSequence{};
RtPlaybackSourceFrame frames[272]{}; unsigned frameCount{};
unsigned char targets[10]{};
RtPlaybackSourceInfo Health() { RtPlaybackSourceInfo info{}; CHECK(readOwner(owner, &info) == 1); return info; }
RtPlaybackProgressResourceInfoV1 Resource(void* receipt = nullptr) {
    RtPlaybackProgressResourceInfoV1 info{1, sizeof(info)};
    CHECK(readResource(owner, receipt ? receipt : progressReceipt, &info) == 1); return info;
}
RtPlaybackProgressResourceInfoV1 Ticket(void* receipt) {
    RtPlaybackProgressResourceInfoV1 info{1, sizeof(info)};
    CHECK(readTicket(owner, receipt, &info) == 1); return info;
}
RizPlaybackInitializationInfoV2 Initialization() {
    RizPlaybackInitializationInfoV2 info{2, sizeof(info)};
    CHECK(readInitialization(owner, &info) == 1); return info;
}
RtPlaybackPlayerWatchInfoV2 PlayerWatch(void* receipt) {
    RtPlaybackPlayerWatchInfoV2 info{2, sizeof(info)};
    CHECK(readPlayer(owner, receipt, &info) == 1); return info;
}
RtPlaybackProgressWatchInfoV1 ProgressWatch(void* receipt) {
    RtPlaybackProgressWatchInfoV1 info{1, sizeof(info)};
    CHECK(readProgress(owner, receipt, &info) == 1); return info;
}
void* Stage(void* receipt = nullptr) {
    auto info = Resource(receipt); void* ticket{};
    CHECK(stageResource(owner, receipt ? receipt : progressReceipt, info.Revision, reinterpret_cast<void*>(info.Reference), &ticket) == 1);
    CHECK(ticket != nullptr); return ticket;
}
bool FencesSame(const RtPlaybackSourceInfo& a, const RtPlaybackSourceInfo& b) {
    return a.WriterSequence == b.WriterSequence && a.SourceSequence == b.SourceSequence && a.SchedulingSequence == b.SchedulingSequence;
}
bool Same(const RtPlaybackSourceInfo& a, const RtPlaybackSourceInfo& b) {
    return FencesSame(a, b) && a.Entered == b.Entered && a.Exited == b.Exited && a.InFlight == b.InFlight
        && a.Faults == b.Faults && a.Flags == b.Flags;
}
template<class T> T Symbol(const char* name, HMODULE module = library) {
    const auto value = GetProcAddress(module, name); CHECK(value != nullptr); return reinterpret_cast<T>(value);
}
bool CallClipCatch(Progress* self, void* value, void* method) {
    __try { clipEntry(self, value, method); return false; }
    __except (GetExceptionCode() == 0xe0423020u ? EXCEPTION_EXECUTE_HANDLER : EXCEPTION_CONTINUE_SEARCH) { return true; }
}
void __cdecl OriginalConstructor(void* self, void* value, void*) { static_cast<Player*>(self)->Source = static_cast<Audio*>(value); }
void __cdecl OriginalMusicPlayer(void* self, void* value, void*) { static_cast<Progress*>(self)->MusicPlayer = static_cast<Player*>(value); }
void __cdecl OriginalSetClip(void* self, void* value, void* method) {
    ++setClips; CHECK((self == &audio || (destinationMode && (self == &destinationAudio
        || (replaceDestinationSource && self == &replacementDestinationAudio)))) && method == nullptr);
    if (throwDestinationClip) RaiseException(0xe0423021u, 0, 0, nullptr);
    static_cast<Audio*>(self)->Clip = value;
}
void __cdecl OriginalPitch(void* self, float value, void*) { ++pitches; static_cast<Audio*>(self)->Pitch = value; }
void __cdecl OriginalResume(void*, float, void*) {
    ++resumeCalls;
    if (resumeReenters) {
        resumeReenters = false;
        ResourceResumeSite(&destinationPlayer, 3.0f, nullptr);
        return;
    }
    if (resumeWrites) pitchEntry(&destinationAudio, 1.0f, nullptr);
    if (resumeChangesGraph) destinationPlayer.Source = &replacementDestinationAudio;
    if (resumeThrows) RaiseException(0xe0423023u, 0, 0, nullptr);
}
void __cdecl OriginalLowerPitch(void* self, float value) { static_cast<Audio*>(self)->Pitch = value; }
void __cdecl OriginalStop(void* self, void*) {
    CHECK(self == &destinationAudio);
    ++stopCalls;
    if (stopThrows) RaiseException(0xe0423023u, 0, 0, nullptr);
}
void __cdecl OriginalLowerTime(void* self, float value) {
    CHECK(self == &destinationAudio);
    ++timeCalls;
    actualTime = value;
}
void __cdecl OriginalEnginePitch(void*, float) {
    ++writerCalls;
    if (writerThrows) RaiseException(0xe0423022u, 0, 0, nullptr);
}
void __cdecl OriginalPlay(void*, unsigned char, void*) {
    if (!nestedPlay) return;
    const auto previous = Health();
    if (nestedForeignThrow) CHECK(CallClipCatch(&foreign, &referenceB, reinterpret_cast<void*>(0x9009)));
    else clipEntry(&foreign, &referenceB, reinterpret_cast<void*>(0x9009));
    if (!nestedForeignChild) CHECK(Health().Entered == previous.Entered);
    // The foreign finally must restore the surrounding current parent.
    clipEntry(&progress, &referenceA, nullptr);
}
void Observe(void*, const RtPlaybackSourceFrame* frame) {
    CHECK(frame && frame->Version == 4 && frame->Size == 168);
    if (!frame) return;
    if (timeObserverWrites && frame->Role == RtSourceSetTime && frame->Stage == RtSourceBefore) {
        timeObserverWrites = false;
        pitchEntry(&destinationAudio, 1.0f, nullptr);
    }
    if (writerObserverReentry && frame->Role == RtSourceEngineSetPitch && frame->Stage == RtSourceBefore) {
        writerObserverReentry = false;
        RtPlaybackDestinationWriterEvidenceV1 during{1, sizeof(during)};
        void* captured = nullptr;
        const char* reason = nullptr;
        CHECK(captureWriterEvidence(owner, &destination, &captured, &reason, &during) == 8 && !captured && !reason
            && during.Count == 1 && during.Flags == (RtDestinationWriterTracked | RtDestinationWriterIncomplete)
            && during.Rows[0].Sequence == frame->Sequence && during.Rows[0].Outcome == RtDestinationWriterInFlight);
        enginePitchEntry(&destinationSourceId, 1.0f);
    }
    if (responsibilityChecks) {
        RtPlaybackSourceFrame current{};
        CHECK(readCurrent(frame->Kind, frame->Slot, &current) == 1);
        CHECK(std::memcmp(&current, frame, sizeof(current)) == 0 && verifyCurrent(owner, frame) == 1);
        auto forged = *frame; forged.Flags ^= RtSourceInitializationResponsibilityFlag;
        CHECK(verifyCurrent(owner, &forged) == 0); ++responsibilityTlsChecks;
        CHECK(!(Health().Flags & RtSourceInitializationResponsibilityFlag));
        if (frame->Flags & RtSourceInitializationResponsibilityFlag) {
            CHECK((frame->Flags & RtSourceDormant) && !(frame->Flags & RtSourceArmed));
            CHECK(frame->Role == RtSourceProgressStartMoveNext || frame->Role == RtSourceSetClip || frame->Role == RtSourceProgressClip);
            if (frame->Stage == RtSourceBefore) {
                CHECK(Health().Flags == RtSourceArmed && !Health().Faults);
                RtPlaybackSourceFrame pending{};
                CHECK(readReceipt(owner, frame->Sequence, frame->Token, &pending) == 0);
                ++responsibilityBefore;
            } else if (frame->Stage == RtSourceOriginalReturned) ++responsibilityReturned;
        }
    }
    if (frame->Stage == RtSourceBefore) {
        lastObservedToken = frame->Token;
        ++observed;
        if (!destinationWriterMode || (frame->Flags & (RtSourceArmed | RtSourceInitializationResponsibilityFlag))) {
            CHECK(frameCount < 272); if (frameCount < 272) frames[frameCount++] = *frame;
        } else if (frame->Role == RtSourceSetPitch || frame->Role == RtSourceLowerSetPitch) unjournaledWriter = *frame;
        if (frame->Role == RtSourceProgressClip) {
            ++resourceCallbacks;
            const auto* actualProgress = destinationMode ? &destination : &progress;
            CHECK(frame->Self == reinterpret_cast<std::uint64_t>(actualProgress));
            if (!(frame->Flags & RtSourceUnknown)) {
                if (!destinationMode) {
                    const auto info = Resource();
                    CHECK(info.Reference == reinterpret_cast<std::uint64_t>(progress.Clip));
                }
                if (futureTicket) {
                    const auto info = Resource();
                    const auto ticket = Ticket(futureTicket);
                    CHECK(!ticket.Current && info.Reference == ticket.Reference && info.Revision == ticket.Revision + 1);
                }
            }
        }
        if (frame->Role == RtSourceProgressPlay) playSequence = frame->Sequence;
        if (frame->Role == RtSourceProgressStartMoveNext) {
            ++startCallbacks;
            if (destinationMode && frame->Self == reinterpret_cast<std::uint64_t>(&destinationStart) && destinationStart.State == 0) {
                if (!destinationWithoutTicket) {
                    initializationTicket = Stage(destinationReceipt);
                    CHECK(Ticket(initializationTicket).Phase == 2 && Ticket(initializationTicket).Current == 1);
                }
                if (destinationReentry) {
                    destinationReentry = false;
                    CHECK(startEntry(&destinationStart, &startClass) == 1);
                }
            } else if (lateMode && frame->Self == reinterpret_cast<std::uint64_t>(&destinationStart)
                && destinationStart.State == 1 && !skipLateBind) {
                RtPlaybackDestinationInitializerInfoV1 info{1, sizeof(info)};
                CHECK(readDestination(owner, destinationReceipt, &info) == 1 && info.Clip == 0);
                CHECK(bindLateClip(owner, destinationReceipt, frame->Sequence, frame->Token ^ 1, &destinationClip) == 0);
                if (replaceBeforeLateBind) lateAsset.Clip = &otherDestinationClip;
                lateBound = bindLateClip(owner, destinationReceipt, frame->Sequence, frame->Token,
                    wrongLateClip || replaceBeforeLateBind ? &otherDestinationClip : &destinationClip) == 1;
                if (lateBound) {
                    CHECK(readDestination(owner, destinationReceipt, &info) == 1 && info.Phase == 3
                        && info.Clip == reinterpret_cast<std::uint64_t>(&destinationClip));
                    CHECK(bindLateClip(owner, destinationReceipt, frame->Sequence, frame->Token, &destinationClip) == 0);
                }
            } else if (frame->Self == reinterpret_cast<std::uint64_t>(&start) && start.State == 0 && bindOnStart) {
                initializationTicket = Stage();
                const auto info = Ticket(initializationTicket);
                CHECK(info.Phase == 2 && info.Current == 1 && info.Initializer && info.InitializerOrdinal);
                CHECK(bindResource(owner, initializationTicket) == 1);
                CHECK(retireResource(owner, initializationTicket) == 0);
                if (interruptStart) {
                    clipEntry(&progress, &referenceB, nullptr);
                    CHECK(Ticket(initializationTicket).Phase == 4 && Ticket(initializationTicket).Current == 0);
                    CHECK(retireResource(owner, initializationTicket) == 0);
                }
                if (withdrawDuringStart) {
                    CHECK(setArmed(owner, Health().OwnerEpoch, 0) == 1);
                    CHECK((Health().Flags & RtSourceWithdrawn) && !(Health().Flags & RtSourceUnknown) && Health().InFlight != 0);
                    CHECK(retireResource(owner, initializationTicket) == 0); ++withdrawInFlightRejections;
                    CHECK(Ticket(initializationTicket).Phase == 2);
                }
            }
            if (retryPriorForCallback) {
                const auto calls = commitCalls;
                CHECK(Health().InFlight != 0);
                CHECK(retryResource(gate, retryPriorForCallback,
                    reinterpret_cast<void*>(Ticket(initializationTicket).Initializer), retryActionForCallback, &clipA) == 2);
                CHECK(commitCalls == calls);
                ++inFlightRetryRejections;
            }
        }
    } else if (frame->Stage == RtSourceOriginalReturned) ++returned;
    else if (frame->Stage == RtSourceAbnormal) ++abnormal;
}
std::uint32_t __cdecl Commit(void*, void*, std::uint32_t action, const RizLogicalSourceSnapshot* source, void*) {
    ++commitCalls;
    CHECK(source && !source->inFlight && source->owner == reinterpret_cast<std::uint64_t>(owner));
    if (destinationResumeHandoffMode) {
        if (action == RizLogicalBeginDestinationResume) {
            CHECK(source->initializer && source->initializedPlayer == reinterpret_cast<std::uint64_t>(&destinationPlayer)
                && source->initializedSource == reinterpret_cast<std::uint64_t>(&destinationAudio)
                && source->initializedClip == reinterpret_cast<std::uint64_t>(&destinationClip)
                && source->entered == source->exited);
            if (!allowDestinationResumeHandoff) return 6;
            destinationResumeHandoffCut = *source;
        } else {
            CHECK((action == 1 || action == 4 || action == 6) && destinationResumeHandoffCut.initializer
                && std::memcmp(&destinationResumeHandoffCut, source, sizeof(*source)) == 0);
        }
        return 0;
    }
    if (action == 5 || (action >= 7 && action <= 10) || action == 12 || action == 13)
        CHECK(source->initializer && source->initializedPlayer == reinterpret_cast<std::uint64_t>(&player)
        && source->initializedSource == reinterpret_cast<std::uint64_t>(&audio) && source->initializedClip == reinterpret_cast<std::uint64_t>(audio.Clip));
    if (action == 12 || action == 13) {
        ++retryAttempts;
        CHECK(action == retryActionForCallback && source->initializer == expectedRetryInitializer);
        if (rejectRetryCommit) return 6;
        ++retryAccepted;
    }
    return 0;
}
void DrainJournal() {
    for (unsigned i = 0; i < frameCount; ++i) {
        RtPlaybackSourceFrame receipt{};
        CHECK(readReceipt(owner, frames[i].Sequence, frames[i].Token, &receipt) == 1);
        CHECK((receipt.Flags & RtSourcePhysicalExitedFlag) != 0);
        if (responsibilityChecks) {
            CHECK(receipt.Stage == RtSourcePhysicalExit && receipt.Version == 4 && receipt.Size == 168);
            CHECK((receipt.Flags & RtSourceInitializationResponsibilityFlag) == (frames[i].Flags & RtSourceInitializationResponsibilityFlag));
            if (receipt.Flags & RtSourceInitializationResponsibilityFlag) ++responsibilityReceipts;
        }
        CHECK(releaseReceipt(owner, frames[i].Sequence, frames[i].Token) == 1);
    }
    frameCount = 0;
}
void Setup(bool host) {
    readOwner = Symbol<decltype(readOwner)>("RtPlaybackSourceReadOwner");
    readReceipt = Symbol<decltype(readReceipt)>("RtPlaybackSourceReadReceipt");
    releaseReceipt = Symbol<decltype(releaseReceipt)>("RtPlaybackSourceReleaseReceipt");
    configure = Symbol<decltype(configure)>("RtPlaybackSourceConfigure");
    setArmed = Symbol<decltype(setArmed)>("RtPlaybackSourceSetArmed");
    readResource = Symbol<decltype(readResource)>("RtPlaybackSourceReadProgressResource");
    stageResource = Symbol<decltype(stageResource)>("RtPlaybackSourceStageProgressResource");
    readTicket = Symbol<decltype(readTicket)>("RtPlaybackSourceReadProgressResourceTicket");
    bindResource = Symbol<decltype(bindResource)>("RtPlaybackSourceBindInitializationResource");
    retireResource = Symbol<decltype(retireResource)>("RtPlaybackSourceRetireProgressResource");
    stagePlayer = Symbol<decltype(stagePlayer)>("RtPlaybackSourceStagePlayerWatch");
    readPlayer = Symbol<decltype(readPlayer)>("RtPlaybackSourceReadPlayerWatch");
    retirePlayer = Symbol<decltype(retirePlayer)>("RtPlaybackSourceRetirePlayerWatch");
    stageProgress = Symbol<decltype(stageProgress)>("RtPlaybackSourceStageProgressWatch");
    readProgress = Symbol<decltype(readProgress)>("RtPlaybackSourceReadProgressWatch");
    retireProgress = Symbol<decltype(retireProgress)>("RtPlaybackSourceRetireProgressWatch");
    retryResource = Symbol<decltype(retryResource)>("RtPlaybackSourceRetryResourceInitialization");
    readInitialization = Symbol<ReadInitialization>("RtPlaybackSourceReadInitialization");
    beginCapture = Symbol<BeginCapture>("RtPlaybackSourceBeginInitialCapture");
    beginHandoff = Symbol<BeginCapture>("RtPlaybackSourceBeginInitializationHandoff");
    logicalAction = Symbol<LogicalAction>("RtPlaybackSourceLogicalAction");
    CHECK(Symbol<decltype(&RtPlaybackProgressResourceVersion)>("RtPlaybackProgressResourceVersion")() == 1);
    owner = Symbol<decltype(&RtPlaybackSourceCreateOwner)>("RtPlaybackSourceCreateOwner")(Observe, nullptr); CHECK(owner);
    const std::uint32_t kinds[] = {RtSourceRef1, RtSourceBool1, RtSourceRef1, RtSourceBooleanReturn0, RtSourceRef1, RtSourceRef1, RtSourceSingle1};
    const std::uint32_t roles[] = {RtSourcePlayerConstructor, RtSourceProgressPlay, RtSourceProgressMusicPlayer, RtSourceProgressStartMoveNext,
        RtSourceProgressClip, RtSourceSetClip, RtSourceSetPitch};
    void* originals[] = {reinterpret_cast<void*>(&OriginalConstructor), reinterpret_cast<void*>(&OriginalPlay), reinterpret_cast<void*>(&OriginalMusicPlayer),
        reinterpret_cast<void*>(&ResourceStartOriginal), reinterpret_cast<void*>(&ResourceClipLeaf), reinterpret_cast<void*>(&OriginalSetClip), reinterpret_cast<void*>(&OriginalPitch)};
    const auto entry = Symbol<decltype(&RtPlaybackSourceGetEntry)>("RtPlaybackSourceGetEntry");
    for (unsigned i = 0; i < 7; ++i) {
        auto* target = i == 5 ? reinterpret_cast<void*>(&ResourceSetClipTarget) : &targets[i];
        if (i == 6 && destinationResumeLeafMode) {
            target = reinterpret_cast<void*>(&ResourcePitchTarget);
            originals[i] = reinterpret_cast<void*>(&ResourcePitchOriginal);
        }
        CHECK(configure(owner, kinds[i], i, roles[i], target, originals[i]) == 1);
    }
    clipEntry = reinterpret_cast<RefEntry>(entry(RtSourceRef1, 4));
    playEntry = reinterpret_cast<BoolEntry>(entry(RtSourceBool1, 1));
    startEntry = reinterpret_cast<StartEntry>(entry(RtSourceBooleanReturn0, 3));
    pitchEntry = reinterpret_cast<PitchEntry>(entry(RtSourceSingle1, 6));
    ResourceSetClipEntry = entry(RtSourceRef1, 5);
    if (destinationResumeMode || destinationResumeLeafMode) {
        const auto original = destinationResumeLeafMode ? &ResourceResumeLeavesOriginal : &OriginalResume;
        CHECK(configure(owner, RtSourceSingle1, 10, RtSourceResume, reinterpret_cast<void*>(&ResourceResumeTarget),
            reinterpret_cast<void*>(original)) == 1);
        ResourceResumeEntry = entry(RtSourceSingle1, 10);
    }
    if (destinationResumeLeafMode) {
        CHECK(configure(owner, RtSourceVoid0, 11, RtSourceAudioStop, reinterpret_cast<void*>(&ResourceStopTarget),
            reinterpret_cast<void*>(&OriginalStop)) == 1);
        CHECK(configure(owner, RtSourceSingle1, 12, RtSourceSetTime, reinterpret_cast<void*>(&ResourceTimeTarget),
            reinterpret_cast<void*>(&ResourceTimeOriginal)) == 1);
        CHECK(configure(owner, RtSourceIcallSingle1, 13, RtSourceLowerSetTime, &lateWrapperClass,
            reinterpret_cast<void*>(&OriginalLowerTime)) == 1);
        CHECK(Symbol<decltype(&RtPlaybackSourceConfigureLowerTime)>("RtPlaybackSourceConfigureLowerTime")(owner, 12, 13) == 1);
        ResourceStopEntry = entry(RtSourceVoid0, 11);
        ResourceTimeEntry = entry(RtSourceSingle1, 12);
        ResourceLowerTimeEntry = entry(RtSourceIcallSingle1, 13);
        ResourcePitchEntry = entry(RtSourceSingle1, 6);
    }
    if (destinationEnginePitch) {
        const auto lowerTarget = destinationResumeLeafMode ? &ResourceLowerPitchThunk : &ResourceLowerPitchTarget;
        const auto lowerOriginal = destinationResumeLeafMode ? &ResourceLowerPitchTarget : &OriginalLowerPitch;
        CHECK(configure(owner, RtSourceIcallSingle1, 7, RtSourceLowerSetPitch,
            reinterpret_cast<void*>(lowerTarget), reinterpret_cast<void*>(lowerOriginal)) == 1);
        ResourceLowerPitchEntry = entry(RtSourceIcallSingle1, 7);
        CHECK(configure(owner, RtSourceIcallSingle1, 8, RtSourceEngineSetPitch,
            reinterpret_cast<void*>(&ResourceEnginePitchTarget), reinterpret_cast<void*>(&OriginalEnginePitch)) == 1);
        CHECK(Symbol<decltype(&RtPlaybackSourceConfigureLowerPitch)>("RtPlaybackSourceConfigureLowerPitch")(owner, 6, 7) == 1);
        CHECK(Symbol<decltype(&RtPlaybackSourceConfigureEnginePitch)>("RtPlaybackSourceConfigureEnginePitch")(
            owner, 7, 8, const_cast<unsigned char*>(&ResourceEnginePitchReturned)) == 1);
        enginePitchEntry = reinterpret_cast<EnginePitchEntry>(entry(RtSourceIcallSingle1, 8));
        ResourceEnginePitchEntry = reinterpret_cast<void*>(enginePitchEntry);
        auto* scheduleTarget = destinationResumeLeafMode ? reinterpret_cast<void*>(&ResourceScheduleTarget) : &targets[9];
        CHECK(configure(owner, RtSourceDouble1, 9, RtSourcePlayScheduled, scheduleTarget,
            reinterpret_cast<void*>(&ResourceScheduledOriginal)) == 1);
        static auto playCache = &ResourceScheduledOriginal;
        const auto callReturn = const_cast<unsigned char*>(&ResourceScheduledEngineReturned);
        const auto reapply = reinterpret_cast<void*>(&ResourceScheduledOriginal);
        const auto reapplyLength = reinterpret_cast<std::uintptr_t>(callReturn) - reinterpret_cast<std::uintptr_t>(reapply);
        CHECK(Symbol<decltype(&RtPlaybackSourceConfigureScheduledEnginePitch)>("RtPlaybackSourceConfigureScheduledEnginePitch")(
            owner, 9, 8, callReturn, reapply, static_cast<std::uint32_t>(reapplyLength),
            &playCache, reinterpret_cast<void*>(&ResourceScheduledOriginal)) == 1);
        scheduledEntry = reinterpret_cast<ScheduledEntry>(entry(RtSourceDouble1, 9));
        ResourceScheduleEntry = entry(RtSourceDouble1, 9);
    }
    CHECK(setArmed(owner, Health().OwnerEpoch, 1) == 1);
    if (destinationResumeMode || destinationResumeLeafMode) {
        const auto registerResume = Symbol<decltype(&RtPlaybackSourceConfigureDestinationResumeObservationV1)>(
            "RtPlaybackSourceConfigureDestinationResumeObservationV1");
        auto* caller = const_cast<unsigned char*>(&ResourceResumeReturned);
        CHECK(registerResume(owner, caller + 1) == 0);
        CHECK(registerResume(owner, caller) == 1);
        CHECK(registerResume(owner, caller) == 0);
    }
    if (destinationResumeLeafMode) {
        const auto registerLeaves = Symbol<decltype(&RtPlaybackSourceConfigureDestinationResumeLeavesV1)>(
            "RtPlaybackSourceConfigureDestinationResumeLeavesV1");
        auto* stop = const_cast<unsigned char*>(&ResourceStopReturned);
        auto* time = const_cast<unsigned char*>(&ResourceTimeReturned);
        auto* pitch = const_cast<unsigned char*>(&ResourcePitchReturned);
        auto* schedule = const_cast<unsigned char*>(&ResourceScheduleReturned);
        CHECK(registerLeaves(owner, stop + 1, time, pitch, schedule) == 0);
        CHECK(registerLeaves(owner, stop, time, pitch, schedule) == 1);
        CHECK(registerLeaves(owner, stop, time, pitch, schedule) == 0);
    }
    CHECK(Symbol<decltype(&RtPlaybackSourceConfigurePlayerWatch)>("RtPlaybackSourceConfigurePlayerWatch")(owner, &playerClass, &audioClass) == 1);
    CHECK(Symbol<decltype(&RtPlaybackSourceConfigureProgressWatch)>("RtPlaybackSourceConfigureProgressWatch")(owner, &progressClass, &startClass) == 1);
    if (destinationMode) {
        static int instanceIdOffset{};
        static std::uint64_t unityObjectClass[24]{};
        unityObjectClass[0xb8 / sizeof(std::uint64_t)] = reinterpret_cast<std::uint64_t>(&instanceIdOffset);
        CHECK(Symbol<decltype(&RtPlaybackSourceConfigureUnityBackingWatch)>("RtPlaybackSourceConfigureUnityBackingWatch")(
            owner, unityObjectClass, &destinationClipClass, instanceIdOffset) == 1);
    }
    CHECK(Symbol<ConfigureInitialization>("RtPlaybackSourceConfigureInitialization")(owner, const_cast<unsigned char*>(&ResourceClipReturned)) == 1);
    if (host) {
        CHECK(Symbol<decltype(&RtPlaybackSourceBindHostProgressWatch)>("RtPlaybackSourceBindHostProgressWatch")(owner, &progress, &progressReceipt) == 1);
        hostReceipt = progressReceipt;
    } else {
        CHECK(stagePlayer(owner, &player, &audio, &playerReceipt) == 1);
        CHECK(stageProgress(owner, &progress, playerReceipt, &progressReceipt) == 1);
        CHECK(Symbol<decltype(&RtPlaybackSourceActivateInitialPlayerWatch)>("RtPlaybackSourceActivateInitialPlayerWatch")(owner, playerReceipt) == 1);
    }
    const unsigned char prefix[] = {0x48, 0x89, 0x51, 0x30, 0x48, 0x83, 0xc1, 0x30, 0xe9};
    CHECK(std::memcmp(reinterpret_cast<const void*>(&ResourceClipLeaf), prefix, sizeof(prefix)) == 0);
}
DWORD WINAPI ForeignWorker(void*) {
    for (unsigned i = 0; i < 32; ++i) {
        clipEntry(&foreign, &referenceB, nullptr); clipEntry(&unrelated, nullptr, reinterpret_cast<void*>(0x12345678));
    }
    return 0;
}
DWORD WINAPI CurrentWorker(void*) { clipEntry(&progress, &referenceB, nullptr); return 0; }
void RunWorker(LPTHREAD_START_ROUTINE work) {
    const auto thread = CreateThread(nullptr, 0, work, nullptr, 0, nullptr); CHECK(thread);
    CHECK(WaitForSingleObject(thread, 10000) == WAIT_OBJECT_0); CloseHandle(thread);
}
DWORD WINAPI DestinationWorker(void*) {
    CHECK(startEntry(&destinationStart, &startClass) == 1);
    return 0;
}
bool CallDestinationStateOneCatch() {
    __try { CHECK(startEntry(&destinationStart, &startClass) == 0); return false; }
    __except (GetExceptionCode() == 0xe0423021u ? EXCEPTION_EXECUTE_HANDLER : EXCEPTION_CONTINUE_SEARCH) { return true; }
}
bool CallWriterCatch() {
    __try { enginePitchEntry(&destinationSourceId, 1.0f); return false; }
    __except (GetExceptionCode() == 0xe0423022u ? EXCEPTION_EXECUTE_HANDLER : EXCEPTION_CONTINUE_SEARCH) { return true; }
}
DWORD WINAPI DestinationWriterWorker(void*) {
    enginePitchEntry(&destinationSourceId, 1.0f);
    return 0;
}
void DestinationWriterChecks(const char* mode, void* completed, const RizPlaybackInitializationInfoV2& info) {
    captureWriterEvidence = Symbol<decltype(captureWriterEvidence)>("RtPlaybackSourceCaptureCompletedInitializerV3");
    RtPlaybackDestinationWriterEvidenceV1 evidence{2, sizeof(evidence)};
    void* selected = nullptr;
    const char* reason = nullptr;
    CHECK(captureWriterEvidence(owner, &destination, &selected, &reason, &evidence) == 1 && !selected && !reason);
    evidence.Version = 1;
    CHECK(captureWriterEvidence(owner, &progress, &selected, &reason, &evidence) != 0 && !selected && !evidence.Flags);
    CHECK(captureWriterEvidence(owner, &destination, &selected, &reason, &evidence) == 0 && selected == completed && !reason
        && evidence.Flags == RtDestinationWriterTracked && evidence.Count == 0 && evidence.OwnerEpoch == info.ownerEpoch
        && evidence.InitializerOrdinal == info.ordinal && evidence.FinalSequence == info.finalSequence
        && evidence.BaselineWriter == info.writer && evidence.CurrentWriter == info.writer
        && evidence.BaselineSource == info.sourceFence && evidence.CurrentSource == info.sourceFence
        && evidence.BaselineScheduling == info.scheduling && evidence.CurrentScheduling == info.scheduling);
    const auto captureCalls = Symbol<decltype(&RtPlaybackSourceCaptureCompletedInitializerV4)>(
        "RtPlaybackSourceCaptureCompletedInitializerV4");
    RtPlaybackDestinationCallEvidenceV1 calls{2, sizeof(calls)};
    selected = nullptr;
    CHECK(captureCalls(owner, &destination, &selected, &reason, &evidence, &calls) == 1 && !selected);
    calls.Version = 1;
    CHECK(captureCalls(owner, &progress, &selected, &reason, &evidence, &calls) != 0 && !selected
        && !calls.Flags && !calls.Count && !calls.InitializerOrdinal);
    CHECK(captureCalls(owner, &destination, &selected, &reason, &evidence, &calls) == 0 && selected == completed && !reason
        && calls.Flags == RtDestinationWriterTracked && !calls.Count && calls.InitializerOrdinal == info.ordinal);
    const bool overflow = std::strstr(mode, "overflow") != nullptr;
    const bool reenter = std::strstr(mode, "nested") != nullptr;
    const bool wrongThread = std::strstr(mode, "foreign-thread") != nullptr;
    const bool throws = std::strstr(mode, "throws") != nullptr;
    const bool scheduled = std::strstr(mode, "scheduled") != nullptr;
    const bool lower = std::strstr(mode, "lower") != nullptr;
    if (wrongThread) RunWorker(DestinationWriterWorker);
    else if (!destinationEnginePitch) pitchEntry(&destinationAudio, 1.0f, nullptr);
    else if (scheduled) scheduledEntry(&destinationAudio, 20.0, nullptr);
    else if (lower) {
        const auto entry = Symbol<decltype(&RtPlaybackSourceGetEntry)>("RtPlaybackSourceGetEntry");
        reinterpret_cast<EnginePitchEntry>(entry(RtSourceIcallSingle1, 7))(&destinationAudio, 1.0f);
    }
    else {
        // The same-value write to a foreign backing is forwarded transparently
        // and must never count toward the scoped source's Writer fence.
        int unrelatedBacking = 31;
        enginePitchEntry(&unrelatedBacking, 1.0f);
        CHECK(Health().WriterSequence == info.writer);
        writerObserverReentry = reenter;
        writerThrows = throws;
        for (unsigned i = 0; i < (overflow ? 9u : 1u); ++i) CHECK(CallWriterCatch() == throws);
    }
    const auto expectedCount = overflow ? 8u : reenter ? 2u : 1u;
    const auto expectedDelta = expectedCount + (overflow ? 1u : 0u);
    CHECK(writerCalls == (!destinationEnginePitch || lower ? 0u : expectedDelta + (!scheduled && !wrongThread ? 1u : 0u)));
    const auto beforeCapture = Health();
    const auto status = captureWriterEvidence(owner, &destination, &selected, &reason, &evidence);
    CHECK(!selected && (wrongThread || throws ? status == 3 && !reason
        : status == 6 && reason && std::strcmp(reason, "writer-fence") == 0));
    using CaptureWithReason = std::uint32_t(__cdecl*)(void*, void*, void**, const char**);
    const auto captureWithReason = Symbol<CaptureWithReason>("RtPlaybackSourceCaptureCompletedInitializerV2");
    CHECK(captureWithReason(owner, &destination, &selected, &reason) == status && !selected && Same(beforeCapture, Health()));
    CHECK(captureCalls(owner, &destination, &selected, &reason, &evidence, &calls) == status
        && !selected && Same(beforeCapture, Health()) && calls.InitializerOrdinal == info.ordinal);
    CHECK(calls.Flags == (RtDestinationWriterTracked | (overflow ? RtDestinationWriterOverflow | RtDestinationWriterIncomplete : 0))
        && calls.Count == expectedCount + (scheduled ? 1u : 0u));
    if (scheduled) {
        const auto& schedule = calls.Rows[0];
        CHECK(schedule.Role == RtSourcePlayScheduled && schedule.Slot == 9 && schedule.Caller
            && schedule.Outcome == RtDestinationWriterReturned && !schedule.ParentRole && !schedule.ParentCaller
            && schedule.Sequence == evidence.Rows[0].ParentSequence);
        CHECK(calls.Rows[1].Caller == reinterpret_cast<std::uint64_t>(&ResourceScheduledEngineReturned)
            && calls.Rows[1].ParentCaller == schedule.Caller && calls.Rows[1].ParentRole == RtSourcePlayScheduled);
    }
    CHECK(evidence.Flags == (RtDestinationWriterTracked | (overflow ? RtDestinationWriterOverflow | RtDestinationWriterIncomplete : 0))
        && evidence.Count == expectedCount && evidence.CurrentWriter == info.writer + expectedDelta
        && evidence.CurrentSource == info.sourceFence && evidence.CurrentScheduling == info.scheduling + (scheduled ? 1u : 0u));
    for (unsigned i = 0; i < expectedCount; ++i) {
        const auto& row = evidence.Rows[i];
        CHECK(row.Sequence > (i ? evidence.Rows[i - 1].Sequence : info.finalSequence)
            && row.Writer == info.writer + i + 1 && row.Source == info.sourceFence && row.Scheduling == evidence.CurrentScheduling);
        CHECK(row.Role == (lower ? RtSourceLowerSetPitch : destinationEnginePitch ? RtSourceEngineSetPitch : RtSourceSetPitch)
            && row.Slot == (lower ? 7u : destinationEnginePitch ? 8u : 6u)
            && row.Receiver == (lower ? RtDestinationWriterWrapper
                : destinationEnginePitch && !wrongThread ? RtDestinationWriterBacking : RtDestinationWriterUnattributed));
        CHECK(row.Outcome == (throws ? RtDestinationWriterAbnormal : wrongThread ? RtDestinationWriterUnknown : RtDestinationWriterReturned)
            && (row.Thread != evidence.OwnerThread) == wrongThread);
        const auto& call = calls.Rows[i + (scheduled ? 1u : 0u)];
        CHECK(call.Sequence == row.Sequence && call.Role == row.Role && call.Slot == row.Slot && call.Caller
            && call.Outcome == row.Outcome && call.ParentRole == row.ParentRole);
        if (reenter && i == 1) CHECK(call.ParentCaller == calls.Rows[0].Caller);
        const bool nested = reenter && i == 1;
        CHECK(row.Flags == (scheduled ? RtDestinationWriterScheduledCallsite | RtDestinationWriterScheduledParent
            : nested ? RtDestinationWriterParentInObserver : wrongThread ? RtDestinationWriterWrongThread : 0)
            && row.ParentSequence == (scheduled ? row.Sequence - 1 : nested ? evidence.Rows[0].Sequence : 0)
            && row.ParentRole == (scheduled ? RtSourcePlayScheduled : nested ? RtSourceEngineSetPitch : 0)
            && row.ParentSlot == (scheduled ? 9u : nested ? 8u : 0)
            && row.ParentWriter == (scheduled ? info.writer : nested ? evidence.Rows[0].Writer : 0));
    }
    if (lower || !destinationEnginePitch) {
        RtPlaybackSourceFrame receipt{};
        CHECK(unjournaledWriter.Sequence == evidence.Rows[0].Sequence && unjournaledWriter.Token
            && (unjournaledWriter.Flags & RtSourceDormant)
            && !readReceipt(owner, unjournaledWriter.Sequence, unjournaledWriter.Token, &receipt));
        CHECK(calls.Rows[0].Caller == unjournaledWriter.Caller && !calls.Rows[0].ParentCaller);
    }
}
bool CallResumeCatch() {
    __try { ResourceResumeSite(&destinationPlayer, 3.0f, nullptr); }
    __except (GetExceptionCode() == 0xe0423023u ? EXCEPTION_EXECUTE_HANDLER : EXCEPTION_CONTINUE_SEARCH) { return true; }
    return false;
}
DWORD WINAPI ForeignResumeWorker(void*) {
    ResourceResumeSite(&destinationPlayer, 3.0f, nullptr);
    return 0;
}
void DestinationResumeChecks(const char* mode, const RizPlaybackInitializationInfoV2& info) {
    const auto capture = Symbol<decltype(&RtPlaybackSourceCaptureCompletedInitializerV5)>(
        "RtPlaybackSourceCaptureCompletedInitializerV5");
    RtPlaybackDestinationWriterEvidenceV1 writers{1, sizeof(writers)};
    RtPlaybackDestinationCallEvidenceV1 calls{1, sizeof(calls)};
    RtPlaybackDestinationResumeEvidenceV1 resume{1, sizeof(resume)};
    const char* reason = nullptr;
    void* selected = nullptr;
    const auto captureDestination = [&] { return capture(owner, &destination, &selected, &reason, &writers, &calls, &resume); };
    const auto before = Health();
    reinterpret_cast<PitchEntry>(ResourceResumeEntry)(&destinationPlayer, 3.0f, nullptr);
    ResourceResumeSite(&player, 3.0f, nullptr);
    ResourceResumeSite(&destinationPlayer, 2.0f, nullptr);
    ResourceResumeSite(&destinationPlayer, 3.0f, &otherClass);
    RunWorker(ForeignResumeWorker);
    CHECK(resumeCalls == 5 && captureDestination() == 0 && selected && !reason && !resume.InitializerOrdinal);
    CHECK(Health().Entered == before.Entered && Health().Exited == before.Exited && FencesSame(before, Health()));

    resumeWrites = true;
    resumeThrows = std::strstr(mode, "throws") != nullptr;
    resumeChangesGraph = std::strstr(mode, "graph") != nullptr;
    const bool reentries = std::strstr(mode, "reenters") != nullptr;
    resumeReenters = reentries;
    CHECK(CallResumeCatch() == resumeThrows);
    CHECK(resumeCalls == (reentries ? 7u : 6u) && pitches == 1 && destinationAudio.Pitch == 1.0f && !Health().InFlight);
    CHECK(captureDestination() == 6 && !selected && reason
        && std::strcmp(reason, resumeChangesGraph ? "final-player-source" : "writer-fence") == 0);
    CHECK(resume.InitializerOrdinal == info.ordinal && resume.Caller == reinterpret_cast<std::uint64_t>(&ResourceResumeReturned)
        && resume.Repeated == (reentries ? 1u : 0u) && resume.Outcome == (resumeThrows ? RtDestinationWriterAbnormal
            : resumeChangesGraph ? RtDestinationWriterUnknown : RtDestinationWriterReturned));
    CHECK(resume.EntrySequence == before.Entered && resume.ExitSequence == resume.EntrySequence + 1
        && resume.EntryWriter == before.WriterSequence && resume.ExitWriter == resume.EntryWriter + 1
        && resume.EntrySource == before.SourceSequence && resume.ExitSource == resume.EntrySource
        && resume.EntryScheduling == before.SchedulingSequence && resume.ExitScheduling == resume.EntryScheduling);
    CHECK(calls.Count == 1 && calls.Rows[0].Sequence == resume.ExitSequence && calls.Rows[0].Role == RtSourceSetPitch
        && calls.Rows[0].Outcome == RtDestinationWriterReturned);
    destinationPlayer.Source = &destinationAudio;
    resumeWrites = resumeThrows = resumeChangesGraph = false;
    ResourceResumeSite(&destinationPlayer, 3.0f, nullptr);
    CHECK(resumeCalls == (reentries ? 8u : 7u) && captureDestination() == 6 && !selected && resume.Repeated == 1
        && resume.ExitSequence == resume.EntrySequence + 1);
    CHECK(capture(owner, &foreign, &selected, &reason, &writers, &calls, &resume) != 0 && !selected && !resume.InitializerOrdinal);
}
void DestinationResumeLeafChecks(const char* mode, const RizPlaybackInitializationInfoV2& info) {
    const auto capture = Symbol<decltype(&RtPlaybackSourceCaptureCompletedInitializerV6)>(
        "RtPlaybackSourceCaptureCompletedInitializerV6");
    RtPlaybackDestinationWriterEvidenceV1 writers{1, sizeof(writers)};
    RtPlaybackDestinationCallEvidenceV1 calls{1, sizeof(calls)};
    RtPlaybackDestinationResumeEvidenceV1 resume{1, sizeof(resume)};
    RtPlaybackDestinationResumeLeavesV1 leaves{1, sizeof(leaves)};
    const char* reason = nullptr;
    void* selected = nullptr;
    const auto read = [&] { return capture(owner, &destination, &selected, &reason, &writers, &calls, &resume, &leaves); };
    CHECK(read() == 0 && selected && !reason && !leaves.InitializerOrdinal);
    // This other Progress shares both the actual Player and AudioSource.
    // The callsite and every leaf can still match while Update belongs to it.
    Progress alias = destination;
    const bool wrongProgress = std::strstr(mode, "wrong-progress") != nullptr;
    if (wrongProgress) ResourceResumeProgress = &alias;
    const bool wrongSite = std::strstr(mode, "wrong-site") != nullptr;
    const bool wrongPitch = std::strstr(mode, "wrong-pitch") != nullptr;
    const bool callback = std::strstr(mode, "callback") != nullptr;
    const bool afterReturn = std::strstr(mode, "after-return") != nullptr;
    stopThrows = std::strstr(mode, "stop-throws") != nullptr;
    ResourceResumeLeafMode = wrongSite ? 1u : 0u;
    ResourceResumePitchBits = wrongPitch ? 0x3f000000u : 0x3f800000u;
    timeObserverWrites = callback;
    CHECK(CallResumeCatch() == stopThrows);
    ResourceResumeProgress = &destination;
    if (afterReturn) pitchEntry(&destinationAudio, 1.0f, nullptr);
    const auto result = read();
    const bool complete = !wrongProgress && !wrongSite && !wrongPitch && !callback && !afterReturn && !stopThrows;
    CHECK(result == (complete ? 0u : 6u) && ((selected != nullptr) == complete));
    if (stopThrows) CHECK(reason && !std::strcmp(reason, "destination-resume-incomplete"));
    CHECK(leaves.InitializerOrdinal == info.ordinal && stopCalls == 1 && !Health().InFlight
        && Health().Entered == Health().Exited && resume.Outcome == (stopThrows ? RtDestinationWriterAbnormal
            : wrongProgress ? RtDestinationWriterUnknown : RtDestinationWriterReturned));
    if (wrongProgress) {
        CHECK(leaves.Count == 8 && (leaves.Flags & RtDestinationWriterIncomplete) && timeCalls == 1 && writerCalls == 2);
        return;
    }
    if (wrongSite || stopThrows) {
        CHECK(leaves.Count == (stopThrows ? 1u : 0u) && (leaves.Flags & RtDestinationWriterIncomplete));
        CHECK(timeCalls == (stopThrows ? 0u : 1u));
        if (stopThrows) CHECK(leaves.Rows[0].Outcome == RtDestinationWriterAbnormal && leaves.Rows[0].PhysicalExit);
        return;
    }
    CHECK(timeCalls == 1 && actualTime == 3.25f && writerCalls == (callback || afterReturn ? 3u : 2u));
    std::printf("Destination Resume leaves=%u flags=%u writer=%llu->%llu scheduling=%llu->%llu\n",
        leaves.Count, leaves.Flags, resume.EntryWriter, resume.ExitWriter, resume.EntryScheduling, resume.ExitScheduling);
    CHECK(leaves.Count == RtDestinationResumeLeafCapacity
        && leaves.Flags == (wrongPitch || callback || afterReturn ? RtDestinationWriterIncomplete : 0));
    if (afterReturn) CHECK(resume.ExitWriter + 1 == writers.CurrentWriter);
    const std::uint32_t roles[] = {RtSourceAudioStop, RtSourceSetTime, RtSourceLowerSetTime, RtSourceSetPitch,
        RtSourceLowerSetPitch, RtSourceEngineSetPitch, RtSourcePlayScheduled, RtSourceEngineSetPitch};
    const std::uint64_t bits[] = {0, 0x40500000u, 0x40500000u, ResourceResumePitchBits, ResourceResumePitchBits,
        ResourceResumePitchBits, 0x4058200000000000ull, 0x3f800000u};
    for (unsigned i = 0; i < RtDestinationResumeLeafCapacity; ++i) {
        const auto& row = leaves.Rows[i];
        CHECK(row.Role == roles[i] && row.ArgBits == bits[i] && row.PhysicalExit && row.Outcome == RtDestinationWriterReturned);
    }
    CHECK(leaves.Rows[0].Caller == reinterpret_cast<std::uint64_t>(&ResourceStopReturned)
        && leaves.Rows[0].Sequence == 0
        && leaves.Rows[1].Caller == reinterpret_cast<std::uint64_t>(&ResourceTimeReturned)
        && leaves.Rows[3].Caller == reinterpret_cast<std::uint64_t>(&ResourcePitchReturned)
        && leaves.Rows[5].Caller == reinterpret_cast<std::uint64_t>(&ResourceEnginePitchReturned)
        && leaves.Rows[6].Caller == reinterpret_cast<std::uint64_t>(&ResourceScheduleReturned)
        && leaves.Rows[7].Caller == reinterpret_cast<std::uint64_t>(&ResourceScheduledEngineReturned));
    CHECK(capture(owner, &foreign, &selected, &reason, &writers, &calls, &resume, &leaves) != 0
        && !selected && !leaves.InitializerOrdinal);
}
struct SuccessorWatches { void* Player; void* Progress; void* Backing; };
SuccessorWatches StageDestinationResumeWatches() {
    SuccessorWatches watches{};
    const auto stageBacking = Symbol<decltype(&RtPlaybackSourceStageUnityBackingWatch)>("RtPlaybackSourceStageUnityBackingWatch");
    CHECK(stagePlayer(owner, &destinationPlayer, &destinationAudio, &watches.Player) == 1 && watches.Player);
    Progress samePlayer = destination;
    CHECK(stageProgress(owner, &samePlayer, watches.Player, &watches.Progress) == 0 && !watches.Progress);
    CHECK(stageBacking(owner, watches.Player, &otherDestinationClip, &watches.Backing) == 0 && !watches.Backing);
    CHECK(stageProgress(owner, &destination, watches.Player, &watches.Progress) == 1 && watches.Progress);
    CHECK(stageBacking(owner, watches.Player, &destinationClip, &watches.Backing) == 1 && watches.Backing);
    return watches;
}
void WriteClosedDestinationPitchAndDrain() {
    DrainJournal();
    pitchEntry(&destinationAudio, 1.0f, nullptr);
    CHECK(frameCount == 3);
    const unsigned writeRoles[] = {RtSourceSetPitch, RtSourceLowerSetPitch, RtSourceEngineSetPitch};
    for (unsigned i = 0; i < frameCount; ++i) {
        const auto& frame = frames[i];
        CHECK(i < 3 && frame.Role == writeRoles[i]);
        // The closed pitch wrappers only notify. The engine scope owes its
        // physical journal exit under the same original-call boundary.
        const bool physical = frame.Role == RtSourceEngineSetPitch;
        RtPlaybackSourceFrame receipt{};
        CHECK(readReceipt(owner, frame.Sequence, frame.Token, &receipt) == (physical ? 1 : 0));
        if (physical) CHECK(receipt.Flags & RtSourcePhysicalExitedFlag);
        CHECK(releaseReceipt(owner, frame.Sequence, frame.Token) == (physical ? 1 : 0));
    }
    frameCount = 0;
    CHECK(!Health().InFlight && Health().Entered == Health().Exited);
}
void DestinationResumeHandoffChecks(const char* mode, void* completed, const RizPlaybackInitializationInfoV2& info) {
    using ReadCompleted = std::uint32_t(__cdecl*)(void*, void*, void*, std::uint32_t, RizPlaybackInitializationInfoV2*);
    const auto verifyPhase = Symbol<ReadCompleted>("RtPlaybackSourceReadCompletedInitializer");
    gate = Symbol<BindGate>("RtPlaybackSourceBindLogicalGate")(owner, Commit, &clipB);
    CHECK(gate && beginCapture(gate, completed, &clipA) == 8 && commitCalls == 0);
    RizPlaybackInitializationInfoV2 read{2, sizeof(read)};
    const bool mustRefuse = std::strstr(mode, "wrong-site") || std::strstr(mode, "after-return")
        || std::strstr(mode, "wrong-pitch") || std::strstr(mode, "callback")
        || std::strstr(mode, "wrong-progress") || std::strstr(mode, "stop-throws");
    if (mustRefuse) {
        CHECK(beginHandoff(gate, completed, &clipA) == 8 && commitCalls == 0);
        CHECK(verifyPhase(owner, &destination, completed, 4, &read) == 6);
        CHECK(Initialization().phase == 4 && Initialization().blocked);
        return;
    }
    CHECK(verifyPhase(owner, &destination, completed, 4, &read) == 0 && read.ordinal == info.ordinal);
    CHECK(beginHandoff(gate, completed, &clipA) == 6 && commitCalls == 1 && Initialization().phase == 4);
    allowDestinationResumeHandoff = true;
    const auto status = beginHandoff(gate, completed, &clipA);
    CHECK(status == 0 && commitCalls == 2);
    if (status) return; // This fixture requires the independently proven Progress origin.
    const auto cut = Health();
    CHECK(destinationResumeHandoffCut.writer == cut.WriterSequence && destinationResumeHandoffCut.source == cut.SourceSequence
        && destinationResumeHandoffCut.scheduling == cut.SchedulingSequence && cut.WriterSequence == info.writer + 2
        && cut.SchedulingSequence == info.scheduling + 2 && cut.SourceSequence == info.sourceFence);
    CHECK(verifyPhase(owner, &destination, completed, 6, &read) == 0 && read.phase == 6);
    CHECK(logicalAction(gate, 1, &clipA) == 0 && logicalAction(gate, 6, &clipA) == 0);
    const auto watches = StageDestinationResumeWatches();
    if (std::strstr(mode, "phase-six-write")) {
        WriteClosedDestinationPitchAndDrain();
        CHECK(verifyPhase(owner, &destination, completed, 6, &read) == 6 && logicalAction(gate, 4, &clipA) == 6);
        CHECK(Initialization().phase == 6 && Initialization().blocked && commitCalls == 4);
        return;
    }
    CHECK(logicalAction(gate, 4, &clipA) == 0 && commitCalls == 5);
    CHECK(verifyPhase(owner, &destination, completed, 7, &read) == 0 && !read.blocked);
    CHECK(Ticket(initializationTicket).Phase == 3 && !Ticket(initializationTicket).Current);
    CHECK(PlayerWatch(watches.Player).Active && ProgressWatch(watches.Progress).Active);
    if (std::strstr(mode, "phase-seven-write")) {
        pitchEntry(&destinationAudio, 1.0f, nullptr);
        CHECK(verifyPhase(owner, &destination, completed, 7, &read) == 6 && commitCalls == 5);
    }
}
RizMusicClockPolicyV1 predecessorPolicy{};
int getTimeMethod{};
float __cdecl PredecessorGetTime(void*, const void*) { return 9.0f; }
std::uintptr_t __cdecl PredecessorClockEnter(const RizSingleFrameV1*, void*) { return 1; }
void __cdecl PredecessorClockExit(const RizSingleFrameV1*, const RizSingleCompletionV1*, void*) {}
std::uint32_t __cdecl ReadPredecessorClock(RizMusicClockSampleV1* sample, void* context) {
    const auto& p = *static_cast<const RizMusicClockPolicyV1*>(context);
    *sample = {1, sizeof(*sample), p.self, p.method, p.runHigh, p.runLow, p.controllerGeneration,
        p.policyGeneration, p.phase, 0, 11.0};
    return 0;
}
void BindPredecessorClock() {
    using SourceBind = std::uint32_t(__cdecl*)(std::uint32_t, void*, void*);
    const RizSingleConfigV1 config{1, sizeof(config), PredecessorGetTime, PredecessorClockEnter, PredecessorClockExit, nullptr};
    CHECK(Symbol<decltype(&RizSingleReturnPrototype_Configure)>("RizSingleReturnPrototype_Configure", singleLibrary)(0, &config) == 0);
    CHECK(Symbol<SourceBind>("RizSingleReturnPrototype_BindFreshSource", singleLibrary)(0, library, owner) == 0);
    predecessorPolicy = {1, sizeof(predecessorPolicy), &player, &getTimeMethod, 17, 19, 7, 1, RizClockPlaying, 0,
        10.0, 1.0, 1.0, 10.0, 100.0, ReadPredecessorClock, &predecessorPolicy, nullptr};
    void* receipt{};
    CHECK(Symbol<decltype(&RizSingleReturnPrototype_PrepareDormantMusicClock)>(
        "RizSingleReturnPrototype_PrepareDormantMusicClock", singleLibrary)(0, 0, &predecessorPolicy, &receipt) == 0 && receipt);
    CHECK(Symbol<decltype(&RizSingleReturnPrototype_ArmDormantMusicClock)>(
        "RizSingleReturnPrototype_ArmDormantMusicClock", singleLibrary)(receipt) == 0);
    const auto entry = Symbol<decltype(&RizSingleReturnPrototype_GetEntry)>("RizSingleReturnPrototype_GetEntry", singleLibrary)(0);
    CHECK(reinterpret_cast<RizSingleOriginal>(entry)(&player, &getTimeMethod) == 2.0f);
    CHECK(Symbol<SourceBind>("RizSingleReturnPrototype_BindLogicalSource", singleLibrary)(0, library, owner) == 0);
}
void DestinationResumeJointHandoffChecks(const char* mode, void* completed, const RizPlaybackInitializationInfoV2& info) {
    using Begin = std::uint32_t(__cdecl*)(std::uint32_t, std::uint64_t, void*, void**);
    using Act = std::uint32_t(__cdecl*)(void*);
    using Read = std::uint32_t(__cdecl*)(void*, RizLogicalHandoffInfoV1*);
    using Verify = std::uint32_t(__cdecl*)(void*, void*, std::uint64_t, std::uint64_t, std::uint64_t);
    using ReadCompleted = std::uint32_t(__cdecl*)(void*, void*, void*, std::uint32_t, RizPlaybackInitializationInfoV2*);
    const auto verifyPhase = Symbol<ReadCompleted>("RtPlaybackSourceReadCompletedInitializer");
    const auto beginSame = Symbol<Begin>("RizSingleReturnPrototype_BeginInitializationHandoff", singleLibrary);
    const auto beginCross = Symbol<Begin>("RizSingleReturnPrototype_BeginCrossRunInitializationHandoff", singleLibrary);
    const auto admit = Symbol<Act>("RizSingleReturnPrototype_AdmitLogicalHandoff", singleLibrary);
    const auto verify = Symbol<Verify>("RizSingleReturnPrototype_VerifyInitializationCapture", singleLibrary);
    const auto open = Symbol<Act>("RizSingleReturnPrototype_OpenTransferredSource", singleLibrary);
    const auto readHandoff = Symbol<Read>("RizSingleReturnPrototype_ReadLogicalHandoff", singleLibrary);
    void* handoff{};
    if (std::strcmp(mode, "destination-late-resume-leaves-handoff-wrong-site") == 0) {
        CHECK(beginSame(0, 1, completed, &handoff) == 8 && !handoff);
        CHECK(beginCross(0, 1, completed, &handoff) == 8 && !handoff);
        CHECK(Initialization().phase == 4 && Initialization().blocked);
        return;
    }
    CHECK(beginSame(0, 1, completed, &handoff) == 6 && !handoff && Initialization().phase == 4);
    RizPlaybackInitializationInfoV2 init{2, sizeof(init)};
    CHECK(verifyPhase(owner, &destination, completed, 4, &init) == 0 && init.ordinal == info.ordinal);
    CHECK(beginCross(0, 1, completed, &handoff) == 0 && handoff);
    if (!handoff) return;
    const auto cut = Health();
    RizLogicalHandoffInfoV1 read{1, sizeof(read)};
    CHECK(readHandoff(handoff, &read) == 0 && read.phase == 1
        && read.sourceWriter == cut.WriterSequence && read.sourceScheduling == cut.SchedulingSequence
        && read.sourceGeneration == cut.SourceSequence && cut.SourceSequence == info.sourceFence
        && cut.WriterSequence == info.writer + 2 && cut.SchedulingSequence == info.scheduling + 2);
    CHECK(admit(handoff) == 0 && readHandoff(handoff, &read) == 0 && read.phase == 2
        && read.newEpoch > read.oldEpoch && read.initialRevision == 2);
    CHECK(verifyPhase(owner, &destination, completed, 6, &init) == 0);
    const auto address = [](void* pointer) { return reinterpret_cast<std::uint64_t>(pointer); };
    CHECK(verify(handoff, owner, address(&destinationPlayer), address(&destinationAudio), address(&destinationClip)) == 0);
    CHECK(verify(handoff, owner, address(&player), address(&destinationAudio), address(&destinationClip)) == 6);
    const auto watches = StageDestinationResumeWatches();
    if (std::strcmp(mode, "destination-late-resume-leaves-handoff-phase-six-write") == 0) {
        WriteClosedDestinationPitchAndDrain();
        CHECK(open(handoff) == 6 && Initialization().phase == 6 && Initialization().blocked);
        CHECK(readHandoff(handoff, &read) == 0 && read.phase == 2);
        return;
    }
    CHECK(open(handoff) == 0 && readHandoff(handoff, &read) == 0 && read.phase == 3);
    CHECK(verifyPhase(owner, &destination, completed, 7, &init) == 0 && init.phase == 7 && !init.blocked);
    CHECK(read.sourceWriter == cut.WriterSequence && read.sourceGeneration == cut.SourceSequence
        && read.sourceScheduling == cut.SchedulingSequence);
    CHECK(PlayerWatch(watches.Player).Active && ProgressWatch(watches.Progress).Active && Ticket(initializationTicket).Phase == 3);
    RizMusicClockPolicyV1 policy{1, sizeof(policy)};
    std::uint32_t active = 1;
    const auto readPolicy = Symbol<decltype(&RizSingleReturnPrototype_ReadClockPolicy)>("RizSingleReturnPrototype_ReadClockPolicy", singleLibrary);
    CHECK(readPolicy(0, &policy, &active) == 0 && !active && policy.self == &player && policy.policyGeneration == 1);
}
void LateDestinationChecks(const char* mode) {
    const auto arm = Symbol<decltype(&RtPlaybackSourceBindLateDestinationInitializerV1)>("RtPlaybackSourceBindLateDestinationInitializerV1");
    bindLateClip = Symbol<decltype(bindLateClip)>("RtPlaybackSourceBindLateDestinationClipV1");
    readDestination = Symbol<decltype(readDestination)>("RtPlaybackSourceReadDestinationInitializerV1");
    using Capture = std::uint32_t(__cdecl*)(void*, void*, void**);
    using ReadCompleted = std::uint32_t(__cdecl*)(void*, void*, void*, std::uint32_t, RizPlaybackInitializationInfoV2*);
    const auto capture = Symbol<Capture>("RtPlaybackSourceCaptureCompletedInitializer");
    using CaptureWithReason = std::uint32_t(__cdecl*)(void*, void*, void**, const char**);
    const auto captureWithReason = Symbol<CaptureWithReason>("RtPlaybackSourceCaptureCompletedInitializerV2");
    const auto readCompleted = Symbol<ReadCompleted>("RtPlaybackSourceReadCompletedInitializer");
    const auto epoch = Health().OwnerEpoch;
    if (destinationWriterMode) {
        gate = Symbol<BindGate>("RtPlaybackSourceBindLogicalGate")(owner, Commit, &clipB);
        CHECK(gate && logicalAction(gate, 0, &clipA) == 0);
    }
    const auto initial = Health();
    destination.Clip = reinterpret_cast<Reference*>(&lateWrapper);
    const auto armWithAsset = [&](LateAsset* asset, void** receipt) {
        return arm(owner, epoch, 3, &startClass, &destination, &destinationAudio, &lateWrapper, &lateWrapperClass,
            asset, &lateAssetClass, receipt);
    };
    CHECK(armWithAsset(&otherLateAsset, &destinationReceipt) == 0 && !destinationReceipt);
    lateAsset.Clip = &destinationClip;
    CHECK(armWithAsset(&lateAsset, &destinationReceipt) == 0 && !destinationReceipt);
    lateAsset.Clip = nullptr;
    lateWrapper.Released = 1;
    CHECK(armWithAsset(&lateAsset, &destinationReceipt) == 0 && !destinationReceipt);
    lateWrapper.Released = 0;
    CHECK(armWithAsset(&lateAsset, &destinationReceipt) == 1 && destinationReceipt && Same(initial, Health()));
    CHECK(ProgressWatch(destinationReceipt).Phase == 2 && !ProgressWatch(destinationReceipt).Active);
    CHECK(bindLateClip(owner, destinationReceipt, 1, 1, &destinationClip) == 0);
    RtPlaybackDestinationInitializerInfoV1 status{1, sizeof(status)};
    CHECK(readDestination(owner, destinationReceipt, &status) == 1 && status.Phase == 0 && !status.Clip);
    const bool earlySource = std::strstr(mode, "early-source") != nullptr;
    const bool notLoaded = std::strstr(mode, "still-null") != nullptr;
    const bool doneFalse = std::strstr(mode, "not-done") != nullptr;
    const bool release = std::strstr(mode, "released") != nullptr;
    const bool fail = std::strstr(mode, "failed") != nullptr;
    const bool noReferences = std::strstr(mode, "no-refcount") != nullptr;
    const bool wrongPlayer = std::strstr(mode, "wrong-player") != nullptr;
    const bool wrongThread = std::strstr(mode, "worker") != nullptr;
    const bool reentry = std::strstr(mode, "reentry") != nullptr;
    const bool changeAsset = std::strstr(mode, "asset-change") != nullptr;
    const bool resourceAba = std::strstr(mode, "resource-aba") != nullptr;
    const bool wrongCaller = std::strstr(mode, "wrong-caller") != nullptr;
    const bool noChild = std::strstr(mode, "no-child") != nullptr;
    skipLateBind = std::strstr(mode, "no-bind") != nullptr;
    wrongLateClip = std::strstr(mode, "wrong-bind") != nullptr;
    replaceBeforeLateBind = std::strstr(mode, "before-bind-replace") != nullptr;
    replaceClipInOriginal = std::strstr(mode, "child-replace") != nullptr;
    changeClipBackingInOriginal = std::strstr(mode, "clip-backing") != nullptr;
    releaseLateInOriginal = std::strstr(mode, "child-release") != nullptr;
    throwDestinationClip = std::strstr(mode, "abnormal") != nullptr;
    destinationWithoutTicket = std::strstr(mode, "no-ticket") != nullptr;
    destinationReentry = reentry;
    if (earlySource) {
        reinterpret_cast<RefEntry>(ResourceSetClipEntry)(&destinationAudio, &otherDestinationClip, nullptr);
        reinterpret_cast<RefEntry>(ResourceSetClipEntry)(&destinationAudio, nullptr, nullptr);
    }
    if (wrongThread) RunWorker(DestinationWorker);
    else CHECK(startEntry(&destinationStart, &startClass) == (reentry ? 0 : 1));
    if (!earlySource && !wrongThread && !reentry)
        CHECK(readDestination(owner, destinationReceipt, &status) == 1 && status.Phase == 2 && !status.Clip);
    void* completed{};
    CHECK(capture(owner, &destination, &completed) != 0 && !completed);
    if (resourceAba) {
        clipEntry(&destination, &referenceA, nullptr);
        clipEntry(&destination, &lateWrapper, nullptr);
        CHECK(!Ticket(initializationTicket).Current);
    }
    if (!notLoaded) lateAsset.Clip = &destinationClip;
    lateAsset.Done = doneFalse ? 0 : 1;
    if (release) lateWrapper.Released = 1;
    if (fail) lateAsset.Failed = 1;
    if (noReferences) lateAsset.RefCount = 0;
    if (changeAsset) lateWrapper.Asset = &otherLateAsset;
    if (wrongPlayer) destinationPlayer.Class = &otherClass;
    if (wrongCaller) ResourceClipMode = 2;
    if (noChild) ResourceClipMode = 1;
    if (!reentry) CHECK(CallDestinationStateOneCatch() == throwDestinationClip);
    CHECK(readDestination(owner, destinationReceipt, &status) == 1);
    if (destinationEnginePitch)
        std::printf("EnginePitch destination completion phase=%u reason=%u faults=%llu\n", status.Phase, status.Reason,
            static_cast<unsigned long long>(Health().Faults));
    const bool badAsset = release || fail || noReferences || changeAsset || resourceAba || doneFalse || destinationWithoutTicket;
    const bool badClip = earlySource || wrongCaller || skipLateBind || wrongLateClip || replaceBeforeLateBind || replaceClipInOriginal
        || changeClipBackingInOriginal || releaseLateInOriginal || throwDestinationClip;
    if (badAsset || badClip || notLoaded || noChild || wrongThread || reentry || wrongPlayer) {
        const auto expected = badAsset ? RtDestinationInitializerResource : badClip ? RtDestinationInitializerWrongClip
            : wrongThread ? RtDestinationInitializerThread : reentry ? RtDestinationInitializerState
            : wrongPlayer ? RtDestinationInitializerReturn : RtDestinationInitializerMissingClip;
        CHECK(status.Phase == (earlySource || wrongThread ? 0u : 5u) && status.Reason == expected);
        CHECK(capture(owner, &destination, &completed) != 0 && !completed);
    } else {
        CHECK(lateBound && status.Phase == 4 && !status.Reason && status.ChildSequence && setClips == 1
            && status.Clip == reinterpret_cast<std::uint64_t>(&destinationClip) && destinationAudio.Clip == &destinationClip);
        CHECK(!Health().Faults);
        CHECK(capture(owner, &destination, &completed) == 0 && completed);
        void* selected = nullptr;
        const char* reason = nullptr;
        CHECK(captureWithReason(owner, &destination, &selected, &reason) == 0 && selected == completed && !reason);

        auto* originalSource = destinationPlayer.Source;
        destinationPlayer.Source = nullptr;
        CHECK(captureWithReason(owner, &destination, &selected, &reason) == 6 && !selected
            && reason && std::strcmp(reason, "final-player-source") == 0);
        destinationPlayer.Source = originalSource;

        lateWrapper.Released = 1;
        CHECK(captureWithReason(owner, &destination, &selected, &reason) == 6 && !selected
            && reason && std::strcmp(reason, "destination-resource-graph") == 0);
        lateWrapper.Released = 0;
        CHECK(captureWithReason(owner, &destination, &selected, &reason) == 0 && selected == completed && !reason);
        RizPlaybackInitializationInfoV2 info{2, sizeof(info)};
        CHECK(readCompleted(owner, &destination, completed, 4, &info) == 0
            && info.yieldSequence < info.finalSequence && info.finalSequence < info.childSequence);
        if (destinationWriterMode) DestinationWriterChecks(mode, completed, info);
        ResourceResumeProgress = &destination;
        if (destinationResumeMode) DestinationResumeChecks(mode, info);
        if (destinationResumeLeafMode) DestinationResumeLeafChecks(mode, info);
        if (destinationResumeHandoffMode) {
            if (singleLibrary) DestinationResumeJointHandoffChecks(mode, completed, info);
            else DestinationResumeHandoffChecks(mode, completed, info);
        }
    }
    CHECK(bindLateClip(owner, destinationReceipt, 1, 1, &destinationClip) == 0);
    DrainJournal();
    CHECK(!Health().InFlight);
    if (wrongPlayer) {
        CHECK(lateBound && setClips == 1 && Health().Faults == 1 && (Health().Flags & RtSourceUnknown));
        CHECK(retireProgress(owner, destinationReceipt) == 0 && ProgressWatch(destinationReceipt).Phase == 2);
    } else if (destinationResumeHandoffMode && std::strstr(mode, "phase-six-write") && Initialization().phase == 6) {
        CHECK(retireProgress(owner, destinationReceipt) == 0 && ProgressWatch(destinationReceipt).Phase == 2);
    } else if (!Health().Faults) {
        CHECK(retireProgress(owner, destinationReceipt) == 1 && ProgressWatch(destinationReceipt).Phase == 3);
    } else {
        CHECK(std::strstr(mode, "foreign-thread") || std::strstr(mode, "throws"));
        CHECK(retireProgress(owner, destinationReceipt) == 0 && ProgressWatch(destinationReceipt).Phase == 2);
    }
}
void DestinationClipObservationChecks(const char* mode) {
    const auto arm = Symbol<decltype(&RtPlaybackSourceArmDestinationStartV1)>("RtPlaybackSourceArmDestinationStartV1");
    const auto readStart = Symbol<decltype(&RtPlaybackSourceReadDestinationStartV1)>("RtPlaybackSourceReadDestinationStartV1");
    const auto readClip = Symbol<decltype(&RtPlaybackSourceReadDestinationClipObservationV1)>("RtPlaybackSourceReadDestinationClipObservationV1");
    const auto disarm = Symbol<decltype(&RtPlaybackSourceDisarmDestinationStartV1)>("RtPlaybackSourceDisarmDestinationStartV1");
    using Capture = std::uint32_t(__cdecl*)(void*, void*, void**);
    const auto capture = Symbol<Capture>("RtPlaybackSourceCaptureCompletedInitializer");
    const auto health = Health();
    std::uint64_t registration{};
    CHECK(arm(owner, health.OwnerEpoch, 3, &targets[3], &startClass, &destination, nullptr, &registration) == 1 && registration);
    RtPlaybackDestinationClipObservationV1 clip{1, sizeof(clip)};
    CHECK(readClip(owner, health.OwnerEpoch + 1, registration, &clip) == 0
        && readClip(owner, health.OwnerEpoch, registration + 1, &clip) == 0);
    destinationReference.Clip = nullptr;
    CHECK(startEntry(&destinationStart, &startClass) == 1);
    CHECK(readClip(owner, health.OwnerEpoch, registration, &clip) == 1
        && clip.Resource == RtDestinationClipResourceNotObserved && !clip.ChildCount);

    // Loading after state zero does not give the passive observer any formal receipt.
    destinationReference.Clip = &destinationClip;
    const bool missing = std::strstr(mode, "no-child") != nullptr;
    const bool nullResource = std::strstr(mode, "null-resource") != nullptr;
    const bool wrongCaller = std::strstr(mode, "wrong-caller") != nullptr;
    const bool wrongClipClass = std::strstr(mode, "wrong-class") != nullptr;
    replaceDestinationSource = std::strstr(mode, "source-change") != nullptr;
    throwDestinationClip = std::strstr(mode, "abnormal") != nullptr;
    if (wrongClipClass) destinationClip.Class = &otherClass;
    if (nullResource) destination.Clip = nullptr;
    if (missing || nullResource) ResourceClipMode = 1;
    if (wrongCaller) ResourceClipMode = 2;
    CHECK(CallDestinationStateOneCatch() == throwDestinationClip);

    RtPlaybackDestinationStartInfoV1 timing{1, sizeof(timing)};
    CHECK(readStart(owner, health.OwnerEpoch, registration, &timing) == 1 && timing.Count == 2
        && timing.Events[0].State == 0 && timing.Events[0].Outcome == RtDestinationStartReturned && timing.Events[0].RawAl == 1
        && timing.Events[1].State == 1 && timing.Events[1].RawAl == 0
        && timing.Events[1].Outcome == (throwDestinationClip ? RtDestinationStartAbnormal : RtDestinationStartReturned));
    CHECK(readClip(owner, health.OwnerEpoch, registration, &clip) == 1 && clip.Registration == registration
        && clip.Resource == (nullResource ? RtDestinationClipResourceNull : RtDestinationClipResourcePresent));
    if (missing || nullResource || wrongCaller) {
        CHECK(!clip.ChildCount && !clip.ChildFlags && !clip.ChildBeforeTick && !clip.ChildExitTick);
        CHECK(setClips == (wrongCaller ? 1u : 0u));
    } else {
        const auto flags = RtDestinationClipMethodMatches | (replaceDestinationSource ? 0u : RtDestinationClipSourceMatches)
            | (wrongClipClass ? 0u : RtDestinationClipClassMatches);
        CHECK(clip.ChildCount == 1 && clip.ChildFlags == flags && setClips == 1
            && clip.ChildBeforeTick >= timing.Events[1].BeforeTick
            && clip.ChildExitTick >= clip.ChildBeforeTick && clip.ChildExitTick <= timing.Events[1].ExitTick
            && clip.ChildOutcome == (throwDestinationClip ? RtDestinationStartAbnormal : RtDestinationStartReturned));
    }
    void* receipt{};
    CHECK(capture(owner, &destination, &receipt) != 0 && !receipt && Same(health, Health()));
    CHECK(disarm(owner, health.OwnerEpoch, registration) == 1
        && readClip(owner, health.OwnerEpoch, registration, &clip) == 0);
}
void DestinationChecks(const char* mode) {
    const auto bind = Symbol<decltype(&RtPlaybackSourceBindDestinationInitializerV1)>("RtPlaybackSourceBindDestinationInitializerV1");
    const auto read = Symbol<decltype(&RtPlaybackSourceReadDestinationInitializerV1)>("RtPlaybackSourceReadDestinationInitializerV1");
    using Capture = std::uint32_t(__cdecl*)(void*, void*, void**);
    using ReadCompleted = std::uint32_t(__cdecl*)(void*, void*, void*, std::uint32_t, RizPlaybackInitializationInfoV2*);
    const auto capture = Symbol<Capture>("RtPlaybackSourceCaptureCompletedInitializer");
    const auto readCompleted = Symbol<ReadCompleted>("RtPlaybackSourceReadCompletedInitializer");
    const auto epoch = Health().OwnerEpoch;
    const auto arm = [&](void** receipt) { return bind(owner, epoch, 3, &startClass, &destination, &destinationAudio,
        &destinationReference, &destinationClip, receipt); };
    if (std::strstr(mode, "old-ticket")) {
        bindOnStart = true;
        CHECK(startEntry(&start, nullptr) == 1 && Initialization().phase == 2);
        const auto before = Initialization();
        CHECK(arm(&destinationReceipt) == 0 && !destinationReceipt);
        CHECK(Initialization().ordinal == before.ordinal && Initialization().enumerator == before.enumerator
            && Initialization().phase == 2 && Ticket(initializationTicket).Current == 1);
        DrainJournal();
        return;
    }
    const bool priorRetired = std::strstr(mode, "retired-prior") != nullptr;
    if (priorRetired) CHECK(retireProgress(owner, progressReceipt) == 1 && ProgressWatch(progressReceipt).Phase == 3);
    const auto before = Health();
    CHECK(bind(owner, epoch + 1, 3, &startClass, &destination, &destinationAudio, &destinationReference, &destinationClip, &destinationReceipt) == 0);
    CHECK(bind(owner, epoch, 4, &startClass, &destination, &destinationAudio, &destinationReference, &destinationClip, &destinationReceipt) == 0);
    CHECK(bind(owner, epoch, 3, &startClass, &progress, &audio, &referenceA, &destinationClip, &destinationReceipt) == 0);
    CHECK(bind(owner, epoch, 3, &startClass, &destination, &audio, &destinationReference, &destinationClip, &destinationReceipt) == 0);
    CHECK(bind(owner, epoch, 3, &startClass, &destination, &destinationAudio, &referenceA, &destinationClip, &destinationReceipt) == 0);
    CHECK(arm(&destinationReceipt) == 1 && destinationReceipt && Same(before, Health()));
    void* another{};
    CHECK(arm(&another) == 0 && !another);
    CHECK(ProgressWatch(destinationReceipt).Phase == 2 && !ProgressWatch(destinationReceipt).Active
        && !ProgressWatch(destinationReceipt).PlayerWatchReceipt && ProgressWatch(progressReceipt).Active == (priorRetired ? 0u : 1u));
    CHECK(Resource(destinationReceipt).Revision == 1);
    void* future = Stage(destinationReceipt);
    CHECK(Ticket(future).Phase == 1 && !Ticket(future).Initializer && bindResource(owner, future) == 0);
    CHECK(retireResource(owner, future) == 1);
    void* completed{};
    CHECK(capture(owner, &destination, &completed) == 8 && !completed);
    Start unrelatedStart{&startClass, nullptr, 0, 0, nullptr, &foreign};
    CHECK(startEntry(&unrelatedStart, nullptr) == 1 && startEntry(&start, nullptr) == 1 && Same(before, Health()));

    const bool missing = std::strstr(mode, "missing") != nullptr;
    const bool wrongClip = std::strstr(mode, "wrong-clip") != nullptr;
    const bool wrongCaller = std::strstr(mode, "caller") != nullptr;
    const bool wrongEnumerator = std::strstr(mode, "enumerator") != nullptr;
    const bool wrongMethod = std::strstr(mode, "method") != nullptr;
    const bool wrongClass = std::strstr(mode, "class") != nullptr;
    const bool worker = std::strstr(mode, "worker") != nullptr;
    const bool resourceChanged = std::strstr(mode, "resource") != nullptr;
    const bool sourceChanged = std::strstr(mode, "source-change") != nullptr;
    const bool reentry = std::strstr(mode, "reentry") != nullptr;
    destinationWithoutTicket = std::strstr(mode, "no-ticket") != nullptr;
    if (worker) RunWorker(DestinationWorker);
    else if (wrongMethod) CHECK(startEntry(&destinationStart, &otherClass) == 1);
    else if (wrongClass) {
        destinationStart.Class = &otherClass;
        CHECK(startEntry(&destinationStart, &startClass) == 1);
    }
    else {
        destinationReentry = reentry;
        CHECK(startEntry(&destinationStart, &startClass) == (reentry ? 0 : 1));
        if (!reentry) {
            CHECK(Initialization().phase == 2 && capture(owner, &destination, &completed) == 8 && !completed);
            if (resourceChanged) clipEntry(&destination, &destinationReference, nullptr);
            if (sourceChanged) destination.Source = &audio;
            if (wrongClip) destinationReference.Clip = &otherDestinationClip;
            if (missing) ResourceClipMode = 1;
            if (wrongCaller) ResourceClipMode = 2;
            auto copy = destinationStart;
            CHECK(startEntry(wrongEnumerator ? &copy : &destinationStart, nullptr) == 0);
        }
    }
    RtPlaybackDestinationInitializerInfoV1 status{1, sizeof(status)};
    CHECK(read(owner, destinationReceipt, &status) == 1 && status.OwnerEpoch == epoch
        && status.Progress == reinterpret_cast<std::uint64_t>(&destination));
    if (missing || wrongClip || wrongCaller || wrongEnumerator || wrongMethod || wrongClass || worker
        || resourceChanged || sourceChanged || reentry || destinationWithoutTicket) {
        const auto reason = missing ? RtDestinationInitializerMissingClip
            : (wrongClip || wrongCaller) ? RtDestinationInitializerWrongClip
            : (resourceChanged || sourceChanged || destinationWithoutTicket) ? RtDestinationInitializerResource : worker ? RtDestinationInitializerThread
            : (wrongMethod || wrongClass) ? RtDestinationInitializerIdentity : RtDestinationInitializerState;
        CHECK(status.Reason == reason && (status.Phase == 5 || status.Phase == 0));
        CHECK(capture(owner, &destination, &completed) != 0 && !completed);
        if (missing) CHECK(!status.ChildSequence && !setClips);
    } else {
        CHECK(status.Phase == 4 && status.Reason == 0 && status.ChildSequence && setClips == 1 && destinationAudio.Clip == &destinationClip);
        CHECK(capture(owner, &destination, &completed) == 0 && completed);
        RizPlaybackInitializationInfoV2 info{2, sizeof(info)};
        CHECK(readCompleted(owner, &destination, completed, 4, &info) == 0
            && info.yieldSequence < info.finalSequence && info.finalSequence < info.childSequence
            && info.source == reinterpret_cast<std::uint64_t>(&destinationAudio)
            && info.clip == reinterpret_cast<std::uint64_t>(&destinationClip)
            && info.player == reinterpret_cast<std::uint64_t>(&destinationPlayer));
        CHECK(capture(owner, &progress, &another) != 0 && !another);
        if (std::strstr(mode, "post-aba")) {
            clipEntry(&destination, &destinationReference, nullptr);
            CHECK(readCompleted(owner, &destination, completed, 4, &info) != 0 && !Ticket(initializationTicket).Current);
            status = {1, sizeof(status)};
            CHECK(read(owner, destinationReceipt, &status) == 1 && status.Phase == 5
                && status.Reason == RtDestinationInitializerResource);
        }
    }
    DrainJournal();
    CHECK(retireProgress(owner, destinationReceipt) == 1 && ProgressWatch(destinationReceipt).Phase == 3
        && !ProgressWatch(destinationReceipt).Active && ProgressWatch(progressReceipt).Active == (priorRetired ? 0u : 1u));
    CHECK(!Health().InFlight && !Health().Faults);
}
void RevisionChecks() {
    const auto baseline = Health();
    void* values[] = {&referenceA, &referenceB, &referenceA, nullptr, nullptr, &referenceB};
    void* methods[] = {nullptr, &startClass, reinterpret_cast<void*>(0x12345678), nullptr, &otherClass, reinterpret_cast<void*>(0x23456789)};
    for (unsigned i = 0; i < 6; ++i) {
        futureTicket = Stage(); const auto before = Resource(); const auto old = progress.Clip;
        clipEntry(&progress, values[i], methods[i]);
        const auto after = Resource(); const auto ticket = Ticket(futureTicket);
        CHECK(after.Revision == before.Revision + 1 && after.ContinuityIdentity == before.ContinuityIdentity);
        CHECK(progress.Clip == values[i] && ticket.Phase == 4 && !ticket.Current);
        CHECK(lastField == &progress.Clip && lastValue == values[i] && lastMethod == methods[i]);
        CHECK(frames[frameCount - 1].ArgBits == reinterpret_cast<std::uint64_t>(values[i]));
        CHECK(old == reinterpret_cast<Reference*>(before.Reference));
        CHECK(retireResource(owner, futureTicket) == 1 && Ticket(futureTicket).Phase == 5);
        futureTicket = nullptr; DrainJournal();
    }
    const auto final = Health();
    CHECK(FencesSame(baseline, final) && final.Entered == baseline.Entered + 6 && final.Exited == baseline.Exited + 6);
    CHECK(barriers == 6 && resourceCallbacks == 6 && returned == 6 && final.Flags == RtSourceArmed);
    RtPlaybackProgressResourceInfoV1 bad{7, sizeof(bad)}; const auto saved = bad;
    CHECK(readResource(owner, progressReceipt, &bad) == 0 && std::memcmp(&bad, &saved, sizeof(bad)) == 0);
    CHECK(bindResource(owner, reinterpret_cast<void*>(0x12345678)) == 0);
}
void ForeignChecks() {
    const auto baseline = Health(); const auto resource = Resource();
    clipEntry(&foreign, &referenceB, &otherClass); clipEntry(&unrelated, nullptr, nullptr);
    RunWorker(ForeignWorker);
    CHECK(Same(baseline, Health()) && Resource().Revision == resource.Revision);
    CHECK(barriers == 66 && observed == 0 && frameCount == 0);
    nestedPlay = true; playEntry(&progress, 1, nullptr);
    CHECK(frameCount == 2 && frames[1].ParentSequence == playSequence && frames[1].Depth == 2);
    CHECK(Health().SchedulingSequence == baseline.SchedulingSequence + 1 && Resource().Revision == resource.Revision + 1);
    DrainJournal();
    nestedForeignChild = true; playEntry(&progress, 1, nullptr);
    CHECK(frameCount == 3 && frames[1].ParentSequence == 0 && frames[1].Depth == 1
        && frames[2].ParentSequence == playSequence && frames[2].Depth == 2);
    DrainJournal();
    nestedForeignChild = false; nestedForeignThrow = true; playEntry(&progress, 1, nullptr);
    CHECK(frameCount == 2 && frames[1].ParentSequence == playSequence && frames[1].Depth == 2);
    CHECK(Health().Flags == RtSourceArmed); DrainJournal();
}
void StartChecks(bool interrupted, bool lateInterrupted) {
    gate = Symbol<BindGate>("RtPlaybackSourceBindLogicalGate")(owner, Commit, &clipB); CHECK(gate);
    futureTicket = Stage(); const auto initialFences = Health(); clipEntry(&progress, &referenceB, nullptr);
    CHECK(FencesSame(initialFences, Health()) && audio.Clip == &clipA && Ticket(futureTicket).Current == 0);
    CHECK(retireResource(owner, futureTicket) == 1); futureTicket = nullptr; DrainJournal();
    bindOnStart = true; interruptStart = interrupted;
    CHECK(startEntry(&start, nullptr) == 1);
    if (interrupted) {
        auto stale = initializationTicket; CHECK(Ticket(stale).Phase == 4 && retireResource(owner, stale) == 1);
        RizPlaybackInitializationInfoV2 invalid{2, sizeof(invalid)};
        CHECK(readInitialization(owner, &invalid) == 1 && invalid.phase == 5 && !invalid.receipt && invalid.blocked);
        interruptStart = false; start.State = 0; DrainJournal(); CHECK(startEntry(&start, nullptr) == 1);
    }
    CHECK(startEntry(&start, nullptr) == 0);
    CHECK(referenceB.Calls == 1 && referenceA.Calls == 0 && setClips == 1 && audio.Clip == &clipB);
    RizPlaybackInitializationInfoV2 candidate{2, sizeof(candidate)};
    CHECK(readInitialization(owner, &candidate) == 1 && candidate.phase == 4 && candidate.receipt);
    CHECK(Ticket(initializationTicket).Phase == 2 && Ticket(initializationTicket).Current == 1);
    if (lateInterrupted) {
        auto old = initializationTicket; clipEntry(&progress, &referenceA, nullptr);
        CHECK(readInitialization(owner, &candidate) == 1 && candidate.phase == 5 && !candidate.receipt);
        CHECK(beginCapture(gate, reinterpret_cast<void*>(Ticket(old).Initializer), &clipA) != 0 && commitCalls == 0);
        CHECK(retireResource(owner, old) == 1); DrainJournal();
        start.State = 0; CHECK(startEntry(&start, nullptr) == 1); CHECK(startEntry(&start, nullptr) == 0);
        CHECK(referenceA.Calls == 1 && setClips == 2 && audio.Clip == &clipA);
        CHECK(readInitialization(owner, &candidate) == 1 && candidate.phase == 4 && candidate.receipt);
    }
    CHECK(beginCapture(gate, reinterpret_cast<void*>(candidate.receipt), &clipA) == 0);
    CHECK(logicalAction(gate, 8, &clipA) == 0);
    const auto continuity = Ticket(initializationTicket).ContinuityIdentity;
    const auto oldWatch = progressReceipt;
    CHECK(stagePlayer(owner, &player, &audio, &playerReceipt) == 1);
    CHECK(stageProgress(owner, &progress, playerReceipt, &progressReceipt) == 1);
    CHECK(Resource().ContinuityIdentity == continuity && Ticket(initializationTicket).Current == 1);
    CHECK(logicalAction(gate, 9, &clipA) == 0 && logicalAction(gate, 10, &clipA) == 0);
    CHECK(Ticket(initializationTicket).Phase == 3 && Ticket(initializationTicket).Current == 0);
    CHECK(retireProgress(owner, oldWatch) == 1 && Resource().ContinuityIdentity == continuity);
    const auto opened = Health(); const auto currentClip = audio.Clip;
    clipEntry(&progress, &referenceB, nullptr);
    CHECK(FencesSame(opened, Health()) && audio.Clip == currentClip && Ticket(initializationTicket).Phase == 3);
    CHECK(logicalAction(gate, 11, &clipA) == 0);
    CHECK(retireResource(owner, initializationTicket) == 1);
    CHECK(readInitialization(owner, &candidate) == 1 && candidate.phase == 7 && !candidate.blocked);
    DrainJournal();
}
RizPlaybackInitializationInfoV2 CompleteActualStart() {
    start.State = 0; bindOnStart = true;
    CHECK(startEntry(&start, nullptr) == 1);
    const auto yielded = Initialization();
    CHECK(yielded.phase == 2 && yielded.blocked && !yielded.receipt && Health().InFlight == 0);
    CHECK(Ticket(initializationTicket).Phase == 2 && Ticket(initializationTicket).Current == 1);
    CHECK(startEntry(&start, nullptr) == 0);
    const auto candidate = Initialization();
    CHECK(candidate.phase == 4 && candidate.receipt && candidate.blocked && Health().InFlight == 0);
    CHECK(candidate.player == reinterpret_cast<std::uint64_t>(&player)
        && candidate.source == reinterpret_cast<std::uint64_t>(&audio)
        && candidate.clip == reinterpret_cast<std::uint64_t>(audio.Clip));
    CHECK(candidate.receipt == Ticket(initializationTicket).Initializer);
    // Each original has really returned and its native physical exit journal
    // is checked before any replacement/capture operation is attempted.
    DrainJournal();
    return candidate;
}
void CheckNoJournalFrames() {
    for (unsigned i = 0; i < frameCount; ++i) {
        CHECK((frames[i].Flags & RtSourceDormant) && !(frames[i].Flags & RtSourceInitializationResponsibilityFlag));
        RtPlaybackSourceFrame receipt{}; std::memset(&receipt, 0xa5, sizeof(receipt));
        const auto untouched = receipt;
        CHECK(readReceipt(owner, frames[i].Sequence, frames[i].Token, &receipt) == 0);
        CHECK(std::memcmp(&receipt, &untouched, sizeof(receipt)) == 0);
        CHECK(releaseReceipt(owner, frames[i].Sequence, frames[i].Token) == 0);
        ++responsibilityNoJournal;
    }
    frameCount = 0;
}
void EnableResponsibilityChecks() {
    readCurrent = Symbol<decltype(readCurrent)>("RtPlaybackSourceReadCurrent");
    verifyCurrent = Symbol<decltype(verifyCurrent)>("RtPlaybackSourceVerifyCurrent");
    responsibilityChecks = true;
}
void ResponsibilityChecks(const char* mode) {
    gate = Symbol<BindGate>("RtPlaybackSourceBindLogicalGate")(owner, Commit, &clipB); CHECK(gate);
    if (std::strstr(mode, "closed")) {
        EnableResponsibilityChecks();
        CHECK(logicalAction(gate, 0, &clipA) == 0);
        // FreshBlocked is still false: even resource roles have no completion
        // row here. Ordinary non-initializer Dormant roles stay unqualified.
        clipEntry(&progress, &referenceA, nullptr);
        playEntry(&progress, 0, nullptr);
        pitchEntry(&audio, 1.0f, nullptr);
        reinterpret_cast<RefEntry>(ResourceSetClipEntry)(&audio, &clipA, nullptr);
        // A host watch has no player/audio roots before the actual Start;
        // those two originals execute transparently with no source frame.
        const unsigned ordinaryFrames = hostReceipt ? 2u : 4u;
        CHECK(pitches == 1 && setClips == 1);
        CHECK(frameCount == ordinaryFrames && responsibilityBefore == 0); CheckNoJournalFrames();
        bindOnStart = true; start.State = 0;
        CHECK(startEntry(&start, nullptr) == 1);
        CHECK(Initialization().phase == 2 && Initialization().blocked);
        CHECK(frameCount == 1 && responsibilityBefore == 0); CheckNoJournalFrames();
        // The real yielded initializer now holds FreshBlocked. Its final
        // parent, exact set_clip child and resource setter each own a row.
        CHECK(startEntry(&start, nullptr) == 0);
        CHECK(Initialization().phase == 4 && responsibilityBefore == 2);
        clipEntry(&progress, &referenceB, nullptr);
        CHECK(Initialization().phase == 5 && Ticket(initializationTicket).Phase == 4);
        CHECK(frameCount == 3 && responsibilityBefore == 3 && responsibilityReturned == 3);
        DrainJournal();
        CHECK(responsibilityReceipts == 3 && responsibilityNoJournal == ordinaryFrames + 1);
        CHECK(Health().Flags == RtSourceArmed && !Health().Faults && !Health().InFlight);
        CHECK(retireResource(owner, initializationTicket) == 1);
        return;
    }
    const auto first = CompleteActualStart();
    CHECK(beginCapture(gate, reinterpret_cast<void*>(first.receipt), &clipA) == 0);
    CHECK(logicalAction(gate, 8, &clipA) == 0);
    EnableResponsibilityChecks();
    if (std::strstr(mode, "worker")) {
        const auto before = Health(); const auto callbacks = observed;
        // This owned process has one owner and no intervening native entry.
        // The previous actual callback token locates the next diagnostic row;
        // it grants no TLS, ticket, root retirement or source authority.
        const auto token = lastObservedToken + 1;
        RunWorker(CurrentWorker);
        const auto after = Health(); RtPlaybackSourceFrame receipt{};
        CHECK(observed == callbacks && frameCount == 0 && responsibilityTlsChecks == 0);
        CHECK(after.Entered == before.Entered + 1 && after.Exited == before.Exited + 1 && !after.InFlight);
        CHECK((after.Flags & RtSourceUnknown) && !(after.Flags & RtSourceInitializationResponsibilityFlag));
        CHECK(readReceipt(owner, after.Entered, token, &receipt) == 1);
        CHECK(receipt.Role == RtSourceProgressClip && receipt.Self == reinterpret_cast<std::uint64_t>(&progress)
            && receipt.OwnerEpoch == after.OwnerEpoch && receipt.Stage == RtSourcePhysicalExit);
        CHECK((receipt.Flags & (RtSourceUnknown | RtSourceDormant | RtSourceReturnedFlag | RtSourcePhysicalExitedFlag))
            == (RtSourceUnknown | RtSourceDormant | RtSourceReturnedFlag | RtSourcePhysicalExitedFlag));
        CHECK(!(receipt.Flags & RtSourceInitializationResponsibilityFlag));
        CHECK(verifyCurrent(owner, &receipt) == 0 && retireResource(owner, initializationTicket) == 0);
        CHECK(releaseReceipt(owner, receipt.Sequence, receipt.Token) == 1); ++responsibilityWorkerReceipts;
        CHECK(Ticket(initializationTicket).Phase == 4 && Initialization().phase == 5);
    } else if (std::strstr(mode, "saturation")) {
        for (unsigned i = 0; i < 256; ++i) clipEntry(&progress, &referenceA, nullptr);
        CHECK(responsibilityBefore == 256 && Health().Flags == RtSourceArmed);
        clipEntry(&progress, &referenceB, nullptr);
        CHECK(frameCount == 257 && responsibilityBefore == 256 && (Health().Flags & RtSourceUnknown));
        const auto failed = frames[256];
        CHECK((failed.Flags & RtSourceUnknown) && !(failed.Flags & RtSourceInitializationResponsibilityFlag));
        frameCount = 256; DrainJournal();
        frames[0] = failed; frameCount = 1; CheckNoJournalFrames(); ++responsibilityAllocationFailures;
        CHECK(responsibilityReceipts == 256 && responsibilityNoJournal == 1);
        CHECK(retireResource(owner, initializationTicket) == 0);
    } else {
        const bool seh = std::strstr(mode, "seh") != nullptr;
        if (seh) { throwBarrier = true; CHECK(CallClipCatch(&progress, &referenceB, nullptr)); }
        else { CHECK(std::strstr(mode, "class")); progress.Class = &otherClass; clipEntry(&progress, &referenceB, nullptr); }
        CHECK((Health().Flags & RtSourceUnknown) && !Health().InFlight && frameCount == 1);
        RtPlaybackSourceFrame receipt{};
        CHECK(readReceipt(owner, frames[0].Sequence, frames[0].Token, &receipt) == 1);
        CHECK((receipt.Flags & (RtSourceUnknown | RtSourcePhysicalExitedFlag)) == (RtSourceUnknown | RtSourcePhysicalExitedFlag));
        CHECK((receipt.Flags & RtSourceInitializationResponsibilityFlag) == (seh ? RtSourceInitializationResponsibilityFlag : 0u));
        CHECK(responsibilityBefore == (seh ? 1u : 0u) && retireResource(owner, initializationTicket) == 0);
        if (seh) CHECK((receipt.Flags & RtSourceAbnormalFlag) && !(receipt.Flags & RtSourceReturnedFlag));
        DrainJournal(); CHECK(responsibilityReceipts == (seh ? 1u : 0u));
    }
    CHECK(!(Health().Flags & RtSourceInitializationResponsibilityFlag));
}
void StagePendingAndRetirePredecessor() {
    const auto previousProgress = progressReceipt;
    const auto previousPlayer = playerReceipt;
    CHECK(stagePlayer(owner, &player, &audio, &playerReceipt) == 1);
    CHECK(stageProgress(owner, &progress, playerReceipt, &progressReceipt) == 1);
    CHECK(PlayerWatch(playerReceipt).Phase == 1 && ProgressWatch(progressReceipt).Phase == 1);
    CHECK(retireProgress(owner, previousProgress) == 1 && ProgressWatch(previousProgress).Phase == 3);
    if (previousPlayer) CHECK(retirePlayer(owner, previousPlayer) == 1 && PlayerWatch(previousPlayer).Phase == 3);
    CHECK(Resource().Current == 1 && Ticket(initializationTicket).Current == 1);
}
void CheckStaleInitializer(void* prior, void* fresh, std::uint32_t action) {
    const auto before = commitCalls;
    CHECK(beginCapture(gate, prior, &clipA) == 2); ++staleRejections;
    CHECK(beginHandoff(gate, prior, &clipA) == 2); ++staleRejections;
    CHECK(retryResource(gate, prior, prior, action, &clipA) == 2); ++staleRejections;
    if (fresh) { CHECK(retryResource(gate, reinterpret_cast<void*>(0x12345678), fresh, action, &clipA) == 2); ++staleRejections; }
    CHECK(commitCalls == before);
}
void Phase6RetryChecks(bool pending, bool handoff, bool same, bool aba) {
    gate = Symbol<BindGate>("RtPlaybackSourceBindLogicalGate")(owner, Commit, &clipB); CHECK(gate);
    const auto originalProgress = progressReceipt;
    const auto originalPlayer = playerReceipt;
    const auto first = CompleteActualStart();
    const auto prior = reinterpret_cast<void*>(first.receipt);
    const auto priorTicket = initializationTicket;
    const auto priorResource = Ticket(priorTicket);
    priorOrdinal = first.ordinal;
    CHECK(referenceA.Calls == 1 && referenceB.Calls == 0 && setClips == 1 && audio.Clip == &clipA);
    CHECK((handoff ? beginHandoff : beginCapture)(gate, prior, &clipA) == 0);
    CHECK(Initialization().phase == 6 && !Initialization().receipt && Initialization().blocked);
    CHECK(logicalAction(gate, 8, &clipA) == 0);
    if (pending) StagePendingAndRetirePredecessor();
    const auto oldPlayer = pending ? playerReceipt : nullptr;
    const auto oldProgress = pending ? progressReceipt : nullptr;
    const auto beforeWrite = Health();
    clipEntry(&progress, same ? &referenceA : &referenceB, nullptr);
    if (aba) clipEntry(&progress, &referenceA, nullptr);
    const auto resource = Resource();
    CHECK(FencesSame(beforeWrite, Health()) && audio.Clip == &clipA && setClips == 1
        && referenceA.Calls == 1 && referenceB.Calls == 0);
    CHECK(resource.Revision == priorResource.Revision + (aba ? 2u : 1u)
        && resource.ContinuityIdentity == priorResource.ContinuityIdentity);
    CHECK(Ticket(priorTicket).Phase == 4 && !Ticket(priorTicket).Current);
    CHECK(Initialization().phase == 5 && Initialization().blocked && !Initialization().receipt);
    const auto calls = commitCalls;
    CHECK(logicalAction(gate, 8, &clipA) == 8 && logicalAction(gate, 9, &clipA) == 8
        && logicalAction(gate, 10, &clipA) == 8 && commitCalls == calls);
    CheckStaleInitializer(prior, nullptr, handoff ? 13u : 12u);
    if (pending) {
        // The old seven-root pending watch is now the sole Progress identity:
        // the host/active predecessor was retired, but no pending root is cut.
        CHECK(ProgressWatch(originalProgress).Phase == 3 && ProgressWatch(oldProgress).Phase == 1
            && !ProgressWatch(oldProgress).Active && PlayerWatch(oldPlayer).Phase == 1);
    }
    DrainJournal();
    retryPriorForCallback = prior; retryActionForCallback = handoff ? 13u : 12u;
    const auto fresh = CompleteActualStart();
    retryPriorForCallback = nullptr;
    const auto candidate = reinterpret_cast<void*>(fresh.receipt);
    freshOrdinal = fresh.ordinal; expectedRetryInitializer = fresh.receipt;
    CHECK(candidate != prior && fresh.ordinal > first.ordinal && fresh.sourceFence > first.sourceFence);
    CHECK(Ticket(priorTicket).Initializer == first.receipt && Ticket(priorTicket).InitializerOrdinal == first.ordinal
        && Ticket(priorTicket).Phase == 4 && !Ticket(priorTicket).Current);
    CHECK(Ticket(initializationTicket).ContinuityIdentity == priorResource.ContinuityIdentity
        && Ticket(initializationTicket).Revision == resource.Revision && Ticket(initializationTicket).Current == 1);
    CHECK(audio.Clip == ((same || aba) ? &clipA : &clipB) && setClips == 2
        && referenceA.Calls == ((same || aba) ? 2u : 1u) && referenceB.Calls == ((same || aba) ? 0u : 1u));
    CheckStaleInitializer(prior, candidate, retryActionForCallback);
    const auto beforeBad = commitCalls;
    CHECK(retryResource(gate, prior, candidate, 11, &clipA) == 1 && commitCalls == beforeBad);
    rejectRetryCommit = true;
    CHECK(retryResource(gate, prior, candidate, retryActionForCallback, &clipA) == 6);
    CHECK(Initialization().phase == 4 && Initialization().receipt == fresh.receipt
        && Ticket(initializationTicket).Current == 1 && Ticket(priorTicket).Current == 0);
    if (pending) CHECK(PlayerWatch(oldPlayer).Phase == 1 && ProgressWatch(oldProgress).Phase == 1);
    rejectRetryCommit = false;
    CHECK(retryResource(gate, prior, candidate, retryActionForCallback, &clipA) == 0);
    CHECK(Initialization().phase == 6 && !Initialization().receipt && Initialization().blocked);
    CHECK(retryAttempts == 2 && retryAccepted == 1 && inFlightRetryRejections == 2);
    CHECK(retryResource(gate, prior, candidate, retryActionForCallback, &clipA) == 2); ++staleRejections;
    CHECK(retireResource(owner, priorTicket) == 1 && Ticket(priorTicket).Phase == 5
        && Ticket(initializationTicket).Current == 1 && Initialization().phase == 6);
    CheckStaleInitializer(prior, candidate, retryActionForCallback);
    CHECK(logicalAction(gate, 8, &clipA) == 0);
    CHECK(stagePlayer(owner, &player, &audio, &playerReceipt) == 1);
    if (pending) {
        CHECK(playerReceipt != oldPlayer && PlayerWatch(oldPlayer).Phase == 3
            && PlayerWatch(playerReceipt).Phase == 1 && ProgressWatch(oldProgress).Phase == 1);
        // Player replacement must leave the unique old Progress identity alive
        // until the exact Progress watch is replaced under the same native lock.
        CHECK(Resource().ContinuityIdentity == priorResource.ContinuityIdentity && Ticket(initializationTicket).Current == 1);
        CHECK(retirePlayer(owner, oldPlayer) == 1 && PlayerWatch(playerReceipt).Phase == 1);
        void* invalid{};
        CHECK(stageProgress(owner, &foreign, playerReceipt, &invalid) == 0 && !invalid);
        CHECK(ProgressWatch(oldProgress).Phase == 1 && Ticket(initializationTicket).Current == 1);
    }
    CHECK(stageProgress(owner, &progress, playerReceipt, &progressReceipt) == 1);
    CHECK(Resource().ContinuityIdentity == priorResource.ContinuityIdentity && Ticket(initializationTicket).Current == 1);
    if (pending) {
        CHECK(progressReceipt != oldProgress && ProgressWatch(oldProgress).Phase == 3);
        CHECK(retireProgress(owner, oldProgress) == 1 && retirePlayer(owner, oldPlayer) == 1);
        CHECK(ProgressWatch(progressReceipt).Phase == 1 && PlayerWatch(playerReceipt).Phase == 1
            && Ticket(initializationTicket).Current == 1); ++pendingReplacements;
    }
    CHECK(retireProgress(owner, originalProgress) == 1 && Ticket(initializationTicket).Current == 1);
    if (originalPlayer) CHECK(retirePlayer(owner, originalPlayer) == 1 && PlayerWatch(playerReceipt).Phase == 1);
    CHECK(logicalAction(gate, 9, &clipA) == 0 && logicalAction(gate, 10, &clipA) == 0);
    CHECK(Initialization().phase == 7 && !Initialization().blocked && Ticket(initializationTicket).Phase == 3);
    CHECK(ProgressWatch(progressReceipt).Phase == 2 && ProgressWatch(progressReceipt).Active
        && PlayerWatch(playerReceipt).Phase == 2 && PlayerWatch(playerReceipt).Active);
    if (pending) {
        CHECK(retireProgress(owner, oldProgress) == 1 && retirePlayer(owner, oldPlayer) == 1);
        CHECK(ProgressWatch(progressReceipt).Active && PlayerWatch(playerReceipt).Active);
    }
    CHECK(retireResource(owner, priorTicket) == 1 && Ticket(priorTicket).Phase == 5);
    CheckStaleInitializer(prior, candidate, retryActionForCallback);
    CHECK(logicalAction(gate, 11, &clipA) == 0 && retireResource(owner, initializationTicket) == 1);
    CHECK(Health().Flags == RtSourceArmed && !Health().Faults && !Health().InFlight);
}
void PendingUnknownChecks(const char* mode) {
    gate = Symbol<BindGate>("RtPlaybackSourceBindLogicalGate")(owner, Commit, &clipB); CHECK(gate);
    const auto first = CompleteActualStart();
    priorOrdinal = first.ordinal;
    const auto prior = reinterpret_cast<void*>(first.receipt);
    CHECK(beginCapture(gate, prior, &clipA) == 0 && logicalAction(gate, 8, &clipA) == 0);
    StagePendingAndRetirePredecessor();
    const auto retainedPlayer = playerReceipt;
    const auto retainedProgress = progressReceipt;
    const auto retainedTicket = initializationTicket;
    if (std::strstr(mode, "worker")) RunWorker(CurrentWorker);
    else if (std::strstr(mode, "seh")) {
        throwBarrier = true; CHECK(CallClipCatch(&progress, &referenceB, nullptr));
    } else {
        CHECK(std::strstr(mode, "class") != nullptr);
        progress.Class = &otherClass; clipEntry(&progress, &referenceB, nullptr);
    }
    CHECK((Health().Flags & RtSourceUnknown) && !Health().InFlight && Health().Entered == Health().Exited);
    CHECK(Initialization().phase == 5 && Initialization().blocked && !Initialization().receipt);
    CHECK(Ticket(retainedTicket).Phase == 4 && !Ticket(retainedTicket).Current);
    if (std::strstr(mode, "withdraw")) {
        CHECK(setArmed(owner, Health().OwnerEpoch, 0) == 1);
        CHECK((Health().Flags & (RtSourceUnknown | RtSourceWithdrawn)) == (RtSourceUnknown | RtSourceWithdrawn));
    }
    const auto before = commitCalls;
    CHECK(retryResource(gate, prior, prior, 12, &clipA) == 3 && logicalAction(gate, 8, &clipA) == 3);
    for (unsigned i = 0; i < 2; ++i) {
        CHECK(retireResource(owner, retainedTicket) == 0); ++unknownRootRefusals;
        CHECK(retireProgress(owner, retainedProgress) == 0); ++unknownRootRefusals;
        CHECK(retirePlayer(owner, retainedPlayer) == 0); ++unknownRootRefusals;
        CHECK(Ticket(retainedTicket).Phase == 4 && ProgressWatch(retainedProgress).Phase == 1
            && PlayerWatch(retainedPlayer).Phase == 1);
    }
    void* rejected{};
    CHECK(stagePlayer(owner, &player, &audio, &rejected) == 0 && !rejected);
    CHECK(stageResource(owner, retainedProgress, Ticket(retainedTicket).Revision + 1, &referenceB, &rejected) == 0 && !rejected);
    CHECK(commitCalls == before && !retryAttempts && unknownRootRefusals == 6);
    // Static owned objects remain rooted for process lifetime. A native known
    // physical exit does not authorize root retirement once owner is Unknown.
    DrainJournal();
}
void WithdrawChecks(const char* mode) {
    const bool future = std::strstr(mode, "future") != nullptr;
    const bool yielded = std::strstr(mode, "yield") != nullptr;
    const bool physical = std::strstr(mode, "inflight") != nullptr;
    const bool phase6 = std::strstr(mode, "phase6") != nullptr;
    const bool consumed = std::strstr(mode, "consumed") != nullptr;
    if (phase6 || consumed) {
        gate = Symbol<BindGate>("RtPlaybackSourceBindLogicalGate")(owner, Commit, &clipB); CHECK(gate);
    }
    if (future) initializationTicket = Stage();
    else if (yielded || physical) {
        bindOnStart = true; withdrawDuringStart = physical;
        CHECK(startEntry(&start, nullptr) == 1);
        CHECK(Initialization().phase == (physical ? 5u : 2u));
        CHECK(withdrawInFlightRejections == (physical ? 1u : 0u));
        DrainJournal();
    } else {
        const auto candidate = CompleteActualStart();
        if (phase6 || consumed) CHECK(beginCapture(gate, reinterpret_cast<void*>(candidate.receipt), &clipA) == 0);
        if (consumed) {
            CHECK(logicalAction(gate, 8, &clipA) == 0);
            StagePendingAndRetirePredecessor();
            CHECK(logicalAction(gate, 9, &clipA) == 0 && logicalAction(gate, 10, &clipA) == 0
                && logicalAction(gate, 11, &clipA) == 0);
        }
    }
    const auto retained = Ticket(initializationTicket);
    CHECK(retained.Phase == (future ? 1u : consumed ? 3u : 2u));
    CHECK(!Health().InFlight && !Health().Faults && !(Health().Flags & RtSourceUnknown));
    CHECK(setArmed(owner, Health().OwnerEpoch, 0) == 1);
    CHECK((Health().Flags & RtSourceWithdrawn) && !(Health().Flags & (RtSourceArmed | RtSourceUnknown)));
    CHECK(!Ticket(initializationTicket).Current && Ticket(initializationTicket).Phase == retained.Phase);
    auto status = retireResource(owner, initializationTicket);
    CHECK(status == 1); if (status == 1) ++withdrawRetired;
    CHECK(Ticket(initializationTicket).Phase == 5 && !Ticket(initializationTicket).Current);
    CHECK(Ticket(initializationTicket).Initializer == retained.Initializer
        && Ticket(initializationTicket).InitializerOrdinal == retained.InitializerOrdinal);
    if (retained.Phase == 2) CHECK(Initialization().phase == 5 && Initialization().blocked && !Initialization().receipt);
    if (consumed) CHECK(Initialization().phase == 7 && !Initialization().blocked);
    status = retireResource(owner, initializationTicket);
    CHECK(status == 1); if (status == 1) ++withdrawRetired;
    void* rejected{};
    CHECK(stageResource(owner, progressReceipt, retained.Revision, reinterpret_cast<void*>(retained.Reference), &rejected) == 0 && !rejected);
    CHECK(setArmed(owner, Health().OwnerEpoch, 1) == 0 && !(Health().Flags & RtSourceArmed));
    CHECK(retireProgress(owner, progressReceipt) == 1);
    if (playerReceipt) CHECK(retirePlayer(owner, playerReceipt) == 1);
    CHECK(withdrawRetired == 2 && !(Health().Flags & RtSourceUnknown) && !Health().InFlight && !Health().Faults);
}
}
extern "C" void __cdecl ResourceBarrierOriginal(void* field, void* value, void* method) {
    ++barriers; lastField = field; lastValue = value; lastMethod = method;
    CHECK(*static_cast<void**>(field) == value);
    if (field == &foreign.Clip && nestedForeignChild) {
        nestedForeignChild = false; clipEntry(&progress, &referenceB, nullptr); nestedForeignChild = true;
    }
    if (throwBarrier || (field == &foreign.Clip && nestedForeignThrow)) RaiseException(0xe0423020u, 0, 0, nullptr);
}
extern "C" void* __cdecl ResourceResolveReference(void* raw) {
    auto* reference = static_cast<Reference*>(raw); CHECK(reference && (reference == progress.Clip || (destinationMode && reference == destination.Clip)));
    if (!reference) return nullptr;
    if (lateMode && raw == &lateWrapper) {
        if (replaceClipInOriginal) lateAsset.Clip = &otherDestinationClip;
        if (changeClipBackingInOriginal) destinationClip.Native = &otherDestinationClipId;
        if (releaseLateInOriginal) lateWrapper.Released = 1;
        return lateWrapper.Asset->Clip;
    }
    if (replaceDestinationSource && reference == &destinationReference) destination.Source = &replacementDestinationAudio;
    ++reference->Calls; return reference->Clip;
}
int main(int argc, char** argv) {
    if (argc != 3 && argc != 4) return 2;
    if (argc == 4 && std::strcmp(argv[2], "destination-late-resume-leaves-handoff") != 0
        && std::strcmp(argv[2], "destination-late-resume-leaves-handoff-phase-six-write") != 0
        && std::strcmp(argv[2], "destination-late-resume-leaves-handoff-wrong-site") != 0) return 2;
    library = LoadLibraryA(argv[1]); if (!library) return 3;
    if (argc == 4) {
        singleLibrary = LoadLibraryA(argv[3]);
        if (!singleLibrary) return 3;
    }
    destinationMode = std::strncmp(argv[2], "destination-", 12) == 0;
    lateMode = std::strncmp(argv[2], "destination-late-", 17) == 0;
    destinationWriterMode = lateMode && std::strstr(argv[2], "evidence") != nullptr;
    destinationResumeMode = lateMode && std::strstr(argv[2], "resume-observation") != nullptr;
    destinationResumeLeafMode = lateMode && std::strstr(argv[2], "resume-leaves") != nullptr;
    destinationResumeHandoffMode = destinationResumeLeafMode && std::strstr(argv[2], "handoff") != nullptr;
    destinationEnginePitch = destinationResumeLeafMode || lateMode && std::strstr(argv[2], "engine-") != nullptr;
    const bool host = destinationMode || std::strncmp(argv[2], "host-", 5) == 0;
    Setup(host);
    if (singleLibrary) BindPredecessorClock();
    if (lateMode) LateDestinationChecks(argv[2]);
    else if (destinationMode && std::strncmp(argv[2], "destination-observe-", 20) == 0) DestinationClipObservationChecks(argv[2]);
    else if (destinationMode) DestinationChecks(argv[2]);
    else if (std::strstr(argv[2], "responsibility")) ResponsibilityChecks(argv[2]);
    else if (std::strstr(argv[2], "pending-unknown")) PendingUnknownChecks(argv[2]);
    else if (std::strstr(argv[2], "withdraw")) WithdrawChecks(argv[2]);
    else if (std::strstr(argv[2], "phase6")) Phase6RetryChecks(std::strstr(argv[2], "pending") != nullptr,
        std::strstr(argv[2], "handoff") != nullptr, std::strstr(argv[2], "same") != nullptr,
        std::strstr(argv[2], "aba") != nullptr);
    else if (std::strstr(argv[2], "revision")) RevisionChecks();
    else if (std::strstr(argv[2], "foreign")) ForeignChecks();
    else if (std::strstr(argv[2], "start")) StartChecks(std::strstr(argv[2], "interrupt") != nullptr,
        std::strstr(argv[2], "late") != nullptr);
    else if (std::strcmp(argv[2], "worker") == 0) {
        futureTicket = Stage(); const auto before = Health(); RunWorker(CurrentWorker); const auto final = Health();
        CHECK(FencesSame(before, final) && final.Entered == before.Entered + 1 && final.Exited == before.Exited + 1 && !final.InFlight);
        CHECK(final.Flags & RtSourceUnknown); CHECK(!observed && barriers == 1 && Ticket(futureTicket).Current == 0);
        CHECK(retireResource(owner, futureTicket) == 0);
    } else if (std::strcmp(argv[2], "seh") == 0) {
        futureTicket = Stage(); throwBarrier = true; CHECK(CallClipCatch(&progress, &referenceB, &otherClass));
        CHECK(barriers == 1 && abnormal == 1 && returned == 0 && progress.Clip == &referenceB && (Health().Flags & RtSourceUnknown));
        CHECK(Ticket(futureTicket).Phase == 4 && !Ticket(futureTicket).Current && retireResource(owner, futureTicket) == 0); DrainJournal();
    } else if (std::strcmp(argv[2], "class") == 0) {
        futureTicket = Stage(); progress.Class = &otherClass; clipEntry(&progress, &referenceB, nullptr);
        CHECK(Health().Flags & RtSourceUnknown); CHECK(barriers == 1 && observed == 1 && Ticket(futureTicket).Current == 0);
        CHECK(retireResource(owner, futureTicket) == 0); DrainJournal();
    } else return 4;
    std::printf("{\"kind\":\"owned-progress-resource-source-helper\",\"mode\":\"%s\",\"singleReturnCoordinator\":%s,\"passed\":%s,\"checks\":%u,\"failures\":%u,\"barriers\":%u,\"resourceBefore\":%u,\"actualSetClip\":%u,\"actualResolveA\":%u,\"actualResolveB\":%u,\"retryAttempts\":%u,\"retryAccepted\":%u,\"staleRejections\":%u,\"pendingReplacements\":%u,\"unknownRootRefusals\":%u,\"inFlightRetryRejections\":%u,\"withdrawRetired\":%u,\"withdrawInFlightRejections\":%u,\"priorOrdinal\":%llu,\"freshOrdinal\":%llu,\"sourceWireBytes\":%zu,\"resourceWireBytes\":%zu,\"responsibilityBefore\":%u,\"responsibilityReturned\":%u,\"responsibilityReceipts\":%u,\"responsibilityNoJournal\":%u,\"responsibilityTlsChecks\":%u,\"responsibilityWorkerReceipts\":%u,\"responsibilityAllocationFailures\":%u,\"gameExecuted\":false}\n",
        argv[2], singleLibrary ? "true" : "false", failures ? "false" : "true", checks, failures, barriers, resourceCallbacks, setClips, referenceA.Calls, referenceB.Calls,
        retryAttempts, retryAccepted, staleRejections, pendingReplacements, unknownRootRefusals, inFlightRetryRejections,
        withdrawRetired, withdrawInFlightRejections, priorOrdinal, freshOrdinal,
        sizeof(RtPlaybackSourceFrame), sizeof(RtPlaybackProgressResourceInfoV1), responsibilityBefore, responsibilityReturned,
        responsibilityReceipts, responsibilityNoJournal, responsibilityTlsChecks, responsibilityWorkerReceipts, responsibilityAllocationFailures);
    return failures ? 1 : 0;
}

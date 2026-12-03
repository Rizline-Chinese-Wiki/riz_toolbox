namespace {
const RtPlaybackSourceFrame* FreshClockJournalLocked(Owner* owner, std::uint64_t sequence, std::uint64_t token) {
    if (!sequence || !token) return nullptr;
    for (const auto& row : owner->Journal)
        if (row.State == 2 && row.Frame.Sequence == sequence && row.Frame.Token == token) return &row.Frame;
    return nullptr;
}
bool FreshClockExited(const RtPlaybackSourceFrame* frame, Owner* owner) {
    const auto good = RtSourceArmed | RtSourceReturnedFlag | RtSourcePhysicalExitedFlag;
    const auto bad = RtSourceDormant | RtSourceUnknown | RtSourceAbnormalFlag | RtSourceWithdrawn;
    return frame && frame->Version == 4 && frame->Size == sizeof(*frame) && !frame->Reserved
        && frame->Owner == reinterpret_cast<std::uint64_t>(owner) && frame->OwnerEpoch == owner->Epoch
        && frame->ThreadId == owner->Thread && frame->Stage == RtSourcePhysicalExit
        && (frame->Flags & good) == good && !(frame->Flags & bad);
}
bool FreshClockBaselineLocked(Owner* owner, const PlayerWatch* player, const ProgressWatch* progress,
    const RizFreshClockBaselineV1& b) {
    if (b.version != 1 || b.size != sizeof(b) || b.reserved || b.ownerEpoch != owner->Epoch
        || b.rootSlot >= SlotCount || b.leafSlot >= SlotCount || b.rootSlot == b.leafSlot || !b.leafCaller
        || owner->Writer != b.writer || owner->Source != b.source || owner->Scheduling != b.scheduling) return false;
    const auto* root = FreshClockJournalLocked(owner, b.rootSequence, b.rootToken);
    const auto* leaf = FreshClockJournalLocked(owner, b.leafSequence, b.leafToken);
    if (!FreshClockExited(root, owner) || !FreshClockExited(leaf, owner)
        || root->ParentSequence || root->Depth != 1 || root->Slot != b.rootSlot || root->Role != b.rootRole
        || !((root->Role == RtSourcePause && root->Kind == RtSourceVoid0 && root->Self == player->Player)
            || (root->Role == RtSourceProgressPlay && root->Kind == RtSourceBool1 && root->ArgBits <= 1 && root->Self == progress->Progress))
        || leaf->Role != RtSourcePauseLeaf || leaf->Kind != RtSourceVoid0 || leaf->Slot != b.leafSlot
        || leaf->Depth != root->Depth + 1 || leaf->ParentSequence != root->Sequence
        || leaf->Self != player->AudioSource || leaf->IncomingMethod || leaf->Caller != b.leafCaller
        || root->WriterSequence != b.writer || leaf->WriterSequence != b.writer
        || root->SourceSequence != b.source || leaf->SourceSequence != b.source
        || root->SchedulingSequence == UINT64_MAX || root->SchedulingSequence + 1 != leaf->SchedulingSequence
        || leaf->SchedulingSequence != b.scheduling) return false;
    const auto& rslot = slots[b.rootSlot]; const auto& lslot = slots[b.leafSlot];
    if (rslot.Configured != 1 || lslot.Configured != 1 || rslot.OwnerValue != owner || lslot.OwnerValue != owner
        || rslot.Role != root->Role || rslot.Kind != root->Kind || lslot.Role != leaf->Role || lslot.Kind != leaf->Kind) return false;
    unsigned children = 0;
    for (const auto& row : owner->Journal) {
        if (!row.State || row.Frame.ParentSequence != root->Sequence) continue;
        if (&row.Frame != leaf || row.State != 2) return false;
        ++children;
    }
    return children == 1;
}
}
extern "C" __declspec(dllexport) std::uint32_t __cdecl RtPlaybackFreshClockVersion() { return 2; }
extern "C" __declspec(dllexport) std::uint32_t __cdecl RtPlaybackSourceEnterFreshClock(
    void* raw, void* rawWatch, const RizFreshClockBaselineV1* baseline, std::uint32_t action,
    RizFreshClockCommit commit, void* request, RizLogicalCommit logicalCommit, void* logicalContext) {
    auto* owner = FindOwner(raw);
    if (!owner || !rawWatch || !commit || !request || action < 1 || action > 4) return 1;
    if (action == 3 ? (!logicalCommit || !logicalContext) : (logicalCommit || logicalContext)) return 1;
    RizFreshClockBaselineV1 basis{};
    if (action == 1 || action == 3) {
        if (!baseline) return 1;
        __try { basis = *baseline; } __except (EXCEPTION_EXECUTE_HANDLER) { return 1; }
    } else if (baseline) return 1;
    AcquireSRWLockExclusive(&owner->Lock);
    std::uint32_t result = 0;
    auto* player = FindPlayerWatchLocked(owner, rawWatch);
    auto* progress = owner->ProgressWatchValue; auto* backing = owner->BackingWatch;
    if (owner->Thread != GetCurrentThreadId()) result = 10;
    else if (owner->Flags != RtSourceArmed || owner->Faults) result = 3;
    else if (owner->Logical && (owner->Logical->FreshClock != request || owner->Logical->Closed)) result = 4;
    else if (action == 3 && owner->Logical) result = 2;
    else if (owner->FreshBlocked || owner->LowerPitchBlocked || owner->AudioBlocked || owner->BackingBlocked) result = 4;
    else if (!owner->LowerPitchEnabled || !owner->EnginePitchEnabled || !owner->LowerTimeEnabled || !owner->ResourceEnabled
        || !player || !progress || !backing || !player->Ordinal || !progress->Ordinal || !backing->Ordinal
        || owner->Watch != player || owner->PendingWatch || owner->PendingProgressWatch || owner->PendingBackingWatch
        || progress->Value != owner || backing->Value != owner || progress->Player != player || backing->Player != player
        || backing->Source != player->AudioSource || backing->SourceFence != player->Source
        || CheckUnityBackingLocked(owner) != 1 || !PlayerWatchOpenedLocked(owner)) result = 6;
    // Subsequent publication runs after the real source original returned but
    // may still owe its finally. Only initial Prepare/Arm need joint drain;
    // the GetTime coordinator independently excludes its own live borrowers.
    else if ((action == 1 || action == 3) && owner->InFlight) result = 8;
    else if ((action == 1 || action == 3) && !FreshClockBaselineLocked(owner, player, progress, basis)) result = 6;
    else {
        const RizFreshSourceSnapshotV1 snapshot{
            reinterpret_cast<std::uint64_t>(owner), owner->Epoch,
            reinterpret_cast<std::uint64_t>(player), player->Ordinal,
            reinterpret_cast<std::uint64_t>(progress), progress->Ordinal,
            reinterpret_cast<std::uint64_t>(backing), backing->Ordinal,
            player->Player, player->AudioSource, progress->Progress, backing->Clip,
            backing->Sample.SourceNative, backing->Sample.ClipNative, player->Source, player->AudioAttempt,
            owner->Writer, owner->Scheduling, owner->Entered, owner->Exited,
            backing->Sample.Offset, backing->Sample.SourceId, backing->Sample.ClipId, 0};
        auto* gate = action == 3 ? new(std::nothrow) LogicalGate{owner, logicalCommit, logicalContext, false, 0, nullptr, request} : nullptr;
        if (action == 3 && !gate) result = 7;
        else {
            result = commit(request, action, &snapshot, gate);
            if (!result && gate) owner->Logical = gate;
            else if (gate) delete gate; // Never registered or observed by a borrower.
        }
    }
    // Success deliberately retains this ONE acquisition for the existing
    // LeaveFresh. Never call CoordinateFresh/ReadReceipt while holding it.
    if (result) ReleaseSRWLockExclusive(&owner->Lock);
    return result;
}

namespace {
// Capture may expose the first failed predicate from this same locked read.
std::uint32_t CompletedMismatch(const char** reason, const char* name) {
    if (reason) *reason = name;
    return 6;
}
std::uint32_t CompletedInitializerLocked(Owner* owner, void* progress, void* expected, std::uint32_t phase = 4,
    const char** reason = nullptr) {
    if (owner->Thread != GetCurrentThreadId()) return 10;
    if (owner->Flags != RtSourceArmed || owner->Faults) return 3;
    if (!owner->WatchProgressClass || !PlayerClassMatches(reinterpret_cast<std::uint64_t>(progress),
        reinterpret_cast<std::uint64_t>(owner->WatchProgressClass))) return CompletedMismatch(reason, "progress-class");
    if (owner->InFlight) return 8;
    auto* value = owner->Initializer;
    // Capture may run at post-Poll before this rooted Progress has completed
    // Start. Only this selection entry reports that known absence as pending;
    // verification of an already-issued private record remains strict.
    if (!expected && phase == 4) {
        if (!ResourceProgressWatchLocked(owner, reinterpret_cast<std::uint64_t>(progress))) return 9;
        if (!value || value->Info.progress != reinterpret_cast<std::uint64_t>(progress)
            || value->Info.phase < 4 || value->Info.phase == 7 && !owner->FreshBlocked) return 8;
    }
    // The existing initializer state machine alone recorded the actual normal
    // yield, clip child, final AL0 and physical exits. This entry selects that
    // completed record; it does not replay or recreate any execution evidence.
    if ((phase != 4 && phase != 6 && phase != 7) || !value || value->Info.phase != phase || value->PhysicalInFlight)
        return CompletedMismatch(reason, "initializer-phase");
    if (phase == 7 ? owner->FreshBlocked : !owner->FreshBlocked)
        return CompletedMismatch(reason, "fresh-block");
    if ((expected && expected != value) || value->Info.progress != reinterpret_cast<std::uint64_t>(progress))
        return CompletedMismatch(reason, "initializer-identity");
    if (!value->Info.yieldSequence || !value->Info.yieldToken || !value->Info.finalSequence || !value->Info.finalToken
        || !value->Info.childSequence || !value->Info.childToken || !value->ChildNormal || value->Children != 1
        || value->Info.yieldSequence >= value->Info.finalSequence || value->Info.finalSequence >= value->Info.childSequence)
        return CompletedMismatch(reason, "callback-history");
    if (owner->Source != value->Info.sourceFence) return CompletedMismatch(reason, "source-fence");
    if (!ReadFinalGraph(value)) return CompletedMismatch(reason, "final-player-source");
    if (phase != 7) {
        const bool resumeBaseline = (phase == 4 || value->ResumeHandoff) && DestinationResumeBaselineLocked(owner, value);
        if (!resumeBaseline && owner->Writer != value->Info.writer) return CompletedMismatch(reason, "writer-fence");
        if (!resumeBaseline && owner->Scheduling != value->Info.scheduling) return CompletedMismatch(reason, "scheduling-fence");
        // Stop can already have affected the destination before any counted writer entered.
        if (!resumeBaseline && ObservedStartupResume(owner, value)) return CompletedMismatch(reason, "destination-resume-incomplete");
        if (value->DestinationWatch && !DestinationInitializerGraphMatchesLocked(owner, value->DestinationWatch))
            return CompletedMismatch(reason, "destination-resource-graph");
        if (!InitializationResourceReadyLocked(owner, value)) return CompletedMismatch(reason, "resource-ticket");
    }
    if (phase == 6 && (!owner->Logical || !owner->Logical->Closed || owner->Logical->Initializer != value))
        return CompletedMismatch(reason, "logical-closed");
    if (phase == 7 && (!owner->Logical || owner->Logical->Closed || !PlayerWatchOpenedLocked(owner)
        || owner->Watch->Player != value->Info.player || owner->Watch->AudioSource != value->Info.source))
        return CompletedMismatch(reason, "logical-open");
    if (phase == 7 && value->ResumeHandoff && !DestinationResumeBaselineLocked(owner, value))
        return CompletedMismatch(reason, "destination-resume-open-fence");
    if (phase == 7 && value->ResumeHandoff && (!owner->ProgressWatchValue || !owner->BackingWatch
        || owner->ProgressWatchValue->Progress != value->Info.progress || owner->BackingWatch->Clip != value->Info.clip))
        return CompletedMismatch(reason, "destination-resume-open-roots");
    if (!owner->WatchProgressClass || !PlayerClassMatches(value->Info.progress, reinterpret_cast<std::uint64_t>(owner->WatchProgressClass)))
        return CompletedMismatch(reason, "recorded-progress-class");
    return 0;
}
RtPlaybackDestinationWriterEvidenceV1 ReadDestinationWriterEvidenceLocked(const Owner* owner, void* progress) {
    const auto* value = owner->Initializer;
    const auto& retained = owner->DestinationWriters;
    if (!value || !retained.InitializerOrdinal || value->Info.ordinal != retained.InitializerOrdinal
        || value->Info.progress != reinterpret_cast<std::uint64_t>(progress)
        || owner->Thread != GetCurrentThreadId()) return {1, sizeof(retained)};

    auto evidence = retained;
    evidence.CurrentWriter = owner->Writer;
    evidence.CurrentSource = owner->Source;
    evidence.CurrentScheduling = owner->Scheduling;
    if (evidence.CurrentWriter < evidence.BaselineWriter || evidence.CurrentWriter - evidence.BaselineWriter != evidence.Count)
        evidence.Flags |= RtDestinationWriterIncomplete;
    auto precedingSequence = evidence.FinalSequence;
    for (std::uint32_t i = 0; i < evidence.Count; ++i) {
        const auto& row = evidence.Rows[i];
        if (row.Sequence <= precedingSequence || row.Writer <= evidence.BaselineWriter
            || row.Writer - evidence.BaselineWriter != i + 1 || row.Outcome == RtDestinationWriterInFlight)
            evidence.Flags |= RtDestinationWriterIncomplete;
        precedingSequence = row.Sequence;
    }
    return evidence;
}
RtPlaybackDestinationCallEvidenceV1 ReadDestinationCallEvidenceLocked(const Owner* owner,
    const RtPlaybackDestinationWriterEvidenceV1& evidence) {
    const auto& retained = owner->DestinationCalls;
    if (!(evidence.Flags & RtDestinationWriterTracked) || evidence.InitializerOrdinal != retained.InitializerOrdinal)
        return {1, sizeof(retained)};
    auto calls = retained;
    if (evidence.CurrentWriter < evidence.BaselineWriter || evidence.CurrentScheduling < evidence.BaselineScheduling
        || evidence.CurrentWriter - evidence.BaselineWriter > calls.Count
        || evidence.CurrentScheduling - evidence.BaselineScheduling != calls.Count - (evidence.CurrentWriter - evidence.BaselineWriter))
        calls.Flags |= RtDestinationWriterIncomplete;
    auto sequence = evidence.FinalSequence;
    for (std::uint32_t i = 0; i < calls.Count; ++i) {
        const auto& row = calls.Rows[i];
        if (row.Sequence <= sequence || row.Outcome == RtDestinationWriterInFlight)
            calls.Flags |= RtDestinationWriterIncomplete;
        sequence = row.Sequence;
    }
    return calls;
}
RtPlaybackDestinationResumeLeavesV1 ReadDestinationResumeLeavesLocked(const Owner* owner,
    const RtPlaybackDestinationWriterEvidenceV1& snapshot) {
    const auto& resume = owner->DestinationResume;
    const auto& retained = owner->DestinationResumeLeaves;
    if (!snapshot.InitializerOrdinal || retained.InitializerOrdinal != snapshot.InitializerOrdinal)
        return {1, sizeof(retained)};
    auto leaves = retained;
    if (leaves.Count != RtDestinationResumeLeafCapacity || resume.InitializerOrdinal != snapshot.InitializerOrdinal
        || resume.Outcome != RtDestinationWriterReturned || resume.Repeated
        || resume.EntryWriter != snapshot.BaselineWriter || resume.EntrySource != snapshot.BaselineSource
        || resume.EntryScheduling != snapshot.BaselineScheduling || resume.ExitWriter != owner->Writer
        || resume.ExitSource != owner->Source || resume.ExitScheduling != owner->Scheduling
        || resume.ExitWriter - resume.EntryWriter != 2 || resume.ExitSource != resume.EntrySource
        || resume.ExitScheduling - resume.EntryScheduling != 2 || resume.ExitSequence - resume.EntrySequence != 7)
        leaves.Flags |= RtDestinationWriterIncomplete;
    if (leaves.Count == RtDestinationResumeLeafCapacity) {
        float time;
        double scheduled;
        const auto timeBits = static_cast<std::uint32_t>(leaves.Rows[1].ArgBits);
        std::memcpy(&time, &timeBits, sizeof(time));
        std::memcpy(&scheduled, &leaves.Rows[6].ArgBits, sizeof(scheduled));
        if (!std::isfinite(time) || time < 0 || !std::isfinite(scheduled) || scheduled < 0
            || leaves.Rows[3].ArgBits != 0x3f800000u || leaves.Rows[7].ArgBits != 0x3f800000u)
            leaves.Flags |= RtDestinationWriterIncomplete;
        for (unsigned i = 0; i < leaves.Count; ++i) {
            const auto& row = leaves.Rows[i];
            if (row.Outcome != RtDestinationWriterReturned || !row.PhysicalExit
                || (i && row.Sequence != resume.EntrySequence + i)) leaves.Flags |= RtDestinationWriterIncomplete;
        }
    }
    return leaves;
}
bool DestinationResumeBaselineLocked(Owner* owner, const Initialization* value) {
    // The original startup has no controlled Clock. Only its exact physical
    // end can replace the initializer's fences for this source-open transaction.
    // The next Clock still needs an independent, current Pause and readback.
    if (!owner->DestinationResumeProgressOwned || owner->Initializer != value || !value->DestinationWatch
        || !value->EnginePitchIdentity || value->PhysicalInFlight || owner->InFlight
        || owner->Flags != RtSourceArmed || owner->Faults || owner->Thread != GetCurrentThreadId()
        || (value->Info.phase != 4 && (!value->ResumeHandoff || (value->Info.phase != 6 && value->Info.phase != 7)))
        || owner->FreshBlocked == (value->Info.phase == 7)
        || !DestinationInitializerGraphMatchesLocked(owner, value->DestinationWatch)
        || (value->Info.phase != 7 && !InitializationResourceReadyLocked(owner, value))) return false;

    const auto& resume = owner->DestinationResume;
    if (resume.EntrySequence != value->Info.childSequence || resume.ExitSequence != owner->Entered
        || owner->Entered != owner->Exited || resume.Caller != reinterpret_cast<std::uint64_t>(owner->DestinationResumeCaller)
        || !owner->DestinationResumeSlot || !DirectRelativeCallMatches(owner->DestinationResumeCaller, owner->DestinationResumeSlot->Target)
        || !LowerTimeBindingMatchesLocked(owner) || !ScheduledEnginePitchBindingMatchesLocked(owner)
        || !ScheduledEnginePlayCacheMatchesLocked(owner, true) || !EnginePitchInitializerGraphLocked(owner, value)) return false;

    const auto snapshot = ReadDestinationWriterEvidenceLocked(owner, reinterpret_cast<void*>(value->Info.progress));
    const auto leaves = ReadDestinationResumeLeavesLocked(owner, snapshot);
    const auto calls = ReadDestinationCallEvidenceLocked(owner, snapshot);
    if (leaves.InitializerOrdinal != value->Info.ordinal || leaves.Count != RtDestinationResumeLeafCapacity || leaves.Flags
        || snapshot.Flags != RtDestinationWriterTracked || snapshot.Count != 2
        || calls.Flags != RtDestinationWriterTracked || calls.Count != 4)
        return false;
    const unsigned countedRows[] = {1, 3, 6, 7};
    for (unsigned i = 0; i < 4; ++i) {
        const auto& physical = leaves.Rows[countedRows[i]];
        const auto& fence = calls.Rows[i];
        if (fence.Sequence != physical.Sequence || fence.Caller != physical.Caller || fence.Slot != physical.Slot
            || fence.Role != physical.Role || fence.Outcome != RtDestinationWriterReturned) return false;
    }
    const unsigned directRows[] = {0, 1, 3, 6};
    for (unsigned i = 0; i < 4; ++i) {
        auto* slot = owner->DestinationResumeDirectSlots[i];
        const auto& row = leaves.Rows[directRows[i]];
        if (!slot || row.Slot != slot->Number || !DestinationResumeDirectLeaf(owner, i, slot, reinterpret_cast<void*>(row.Caller)))
            return false;
    }

    UnityBackingWatch probe{};
    probe.Source = value->Info.source; probe.SourceClass = reinterpret_cast<std::uint64_t>(owner->WatchAudioClass);
    probe.Clip = value->Info.clip; probe.ClipClass = owner->UnityClipClass;
    UnityBackingSample actual{};
    const UnityBackingSample expected{value->EnginePitchSourceNative, value->EnginePitchClipNative,
        value->EnginePitchOffset, value->EnginePitchSourceId, value->EnginePitchClipId, true};
    return ReadUnityBackingSample(owner, &probe, &actual) && EqualUnityBackingSample(actual, expected);
}
std::uint32_t CaptureCompletedInitializer(void* raw, void* progress, void** output, const char** detail,
    RtPlaybackDestinationWriterEvidenceV1* evidence = nullptr, RtPlaybackDestinationCallEvidenceV1* calls = nullptr,
    RtPlaybackDestinationResumeEvidenceV1* resume = nullptr, RtPlaybackDestinationResumeLeavesV1* leaves = nullptr) {
    auto* owner = FindOwner(raw); if (!owner || !progress || !output) return 1;
    __try { *output = nullptr; if (detail) *detail = nullptr; } __except (EXCEPTION_EXECUTE_HANDLER) { return 1; }
    AcquireSRWLockExclusive(&owner->Lock);
    const char* reason = nullptr;
    auto result = CompletedInitializerLocked(owner, progress, nullptr, 4, &reason);
    __try {
        if (!result) *output = owner->Initializer;
        if (detail) *detail = reason;
        if (evidence) {
            const auto snapshot = ReadDestinationWriterEvidenceLocked(owner, progress);
            *evidence = snapshot;
            if (calls) *calls = ReadDestinationCallEvidenceLocked(owner, snapshot);
            if (leaves) *leaves = ReadDestinationResumeLeavesLocked(owner, snapshot);
            if (resume) {
                const auto& observed = owner->DestinationResume;
                *resume = snapshot.InitializerOrdinal && observed.InitializerOrdinal == snapshot.InitializerOrdinal
                    ? observed : RtPlaybackDestinationResumeEvidenceV1{1, sizeof(*resume)};
            }
        }
    } __except (EXCEPTION_EXECUTE_HANDLER) { result = 1; }
    ReleaseSRWLockExclusive(&owner->Lock); return result;
}
}
extern "C" __declspec(dllexport) std::uint32_t __cdecl RtPlaybackCompletedInitializerVersion() { return 1; }
extern "C" __declspec(dllexport) std::uint32_t __cdecl RtPlaybackSourceCaptureCompletedInitializer(
    void* raw, void* progress, void** output) {
    return CaptureCompletedInitializer(raw, progress, output, nullptr);
}
extern "C" __declspec(dllexport) std::uint32_t __cdecl RtPlaybackSourceCaptureCompletedInitializerV2(
    void* raw, void* progress, void** output, const char** detail) {
    if (!detail) return 1;
    return CaptureCompletedInitializer(raw, progress, output, detail);
}
std::uint32_t __cdecl RtPlaybackSourceCaptureCompletedInitializerV3(
    void* raw, void* progress, void** output, const char** detail, RtPlaybackDestinationWriterEvidenceV1* evidence) {
    if (!detail || !evidence) return 1;
    __try { if (evidence->Version != 1 || evidence->Size != sizeof(*evidence)) return 1; }
    __except (EXCEPTION_EXECUTE_HANDLER) { return 1; }
    return CaptureCompletedInitializer(raw, progress, output, detail, evidence);
}
std::uint32_t __cdecl RtPlaybackSourceCaptureCompletedInitializerV4(
    void* raw, void* progress, void** output, const char** detail, RtPlaybackDestinationWriterEvidenceV1* evidence,
    RtPlaybackDestinationCallEvidenceV1* calls) {
    if (!detail || !evidence || !calls) return 1;
    __try {
        if (evidence->Version != 1 || evidence->Size != sizeof(*evidence)
            || calls->Version != 1 || calls->Size != sizeof(*calls)) return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) { return 1; }
    return CaptureCompletedInitializer(raw, progress, output, detail, evidence, calls);
}
int __cdecl RtPlaybackSourceConfigureDestinationResumeObservationV1(void* raw, void* caller) {
    auto* owner = FindOwner(raw);
    if (!owner || !caller) return 0;
    AcquireSRWLockExclusive(&owner->Lock);
    Slot* resume = nullptr;
    unsigned count = 0;
    for (auto& slot : slots) if (slot.OwnerValue == owner && slot.Configured == 1 && slot.Role == RtSourceResume) {
        resume = &slot;
        ++count;
    }
    const bool valid = count == 1 && resume->Kind == RtSourceSingle1 && resume->Original
        && owner->Thread == GetCurrentThreadId() && owner->Flags == RtSourceArmed && !owner->Faults
        && !owner->InFlight && !owner->Watch && !owner->PendingWatch && !owner->Initializer && !owner->DestinationResumeSlot
        && DirectRelativeCallMatches(caller, resume->Target);
    if (valid) {
        owner->DestinationResumeSlot = resume;
        InterlockedExchangePointer(&owner->DestinationResumeCaller, caller);
    }
    ReleaseSRWLockExclusive(&owner->Lock);
    return valid ? 1 : 0;
}
int __cdecl RtPlaybackSourceConfigureDestinationResumeLeavesV1(void* raw,
    void* stopCaller, void* timeCaller, void* pitchCaller, void* scheduledCaller) {
    auto* owner = FindOwner(raw);
    if (!owner) return 0;
    const std::uint32_t roles[] = {RtSourceAudioStop, RtSourceSetTime, RtSourceSetPitch, RtSourcePlayScheduled};
    const std::uint32_t kinds[] = {RtSourceVoid0, RtSourceSingle1, RtSourceSingle1, RtSourceDouble1};
    void* callers[] = {stopCaller, timeCaller, pitchCaller, scheduledCaller};
    Slot* direct[4]{};
    AcquireSRWLockExclusive(&owner->Lock);
    bool valid = owner->Thread == GetCurrentThreadId() && owner->Flags == RtSourceArmed && !owner->Faults
        && !owner->InFlight && !owner->Watch && !owner->PendingWatch && !owner->Initializer
        && owner->DestinationResumeSlot && !owner->DestinationResumeDirectSlots[0]
        && LowerTimeBindingMatchesLocked(owner) && ScheduledEnginePitchBindingMatchesLocked(owner);
    if (valid) {
        const auto start = reinterpret_cast<std::uintptr_t>(owner->DestinationResumeSlot->Target);
        auto previous = start;
        for (unsigned i = 0; valid && i < 4; ++i) {
            const auto at = reinterpret_cast<std::uintptr_t>(callers[i]);
            valid = at > previous && at - start <= 720;
            previous = at;
            for (auto& slot : slots) if (slot.Configured == 1 && slot.OwnerValue == owner && slot.Role == roles[i]) {
                valid = valid && !direct[i] && slot.Kind == kinds[i] && slot.Original
                    && DirectRelativeCallMatches(callers[i], slot.Target);
                direct[i] = &slot;
            }
            valid = valid && direct[i];
        }
        if (valid) {
            std::memcpy(owner->DestinationResumeDirectSlots, direct, sizeof(direct));
            std::memcpy(owner->DestinationResumeDirectCallers, callers, sizeof(callers));
        }
    }
    ReleaseSRWLockExclusive(&owner->Lock);
    return valid ? 1 : 0;
}
std::uint32_t __cdecl RtPlaybackSourceCaptureCompletedInitializerV5(
    void* raw, void* progress, void** output, const char** detail, RtPlaybackDestinationWriterEvidenceV1* evidence,
    RtPlaybackDestinationCallEvidenceV1* calls, RtPlaybackDestinationResumeEvidenceV1* resume) {
    if (!detail || !evidence || !calls || !resume) return 1;
    __try {
        if (evidence->Version != 1 || evidence->Size != sizeof(*evidence)
            || calls->Version != 1 || calls->Size != sizeof(*calls)
            || resume->Version != 1 || resume->Size != sizeof(*resume)) return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) { return 1; }
    return CaptureCompletedInitializer(raw, progress, output, detail, evidence, calls, resume);
}
std::uint32_t __cdecl RtPlaybackSourceCaptureCompletedInitializerV6(
    void* raw, void* progress, void** output, const char** detail, RtPlaybackDestinationWriterEvidenceV1* evidence,
    RtPlaybackDestinationCallEvidenceV1* calls, RtPlaybackDestinationResumeEvidenceV1* resume, RtPlaybackDestinationResumeLeavesV1* leaves) {
    if (!detail || !evidence || !calls || !resume || !leaves) return 1;
    __try {
        if (evidence->Version != 1 || evidence->Size != sizeof(*evidence)
            || calls->Version != 1 || calls->Size != sizeof(*calls)
            || resume->Version != 1 || resume->Size != sizeof(*resume)
            || leaves->Version != 1 || leaves->Size != sizeof(*leaves)) return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) { return 1; }
    return CaptureCompletedInitializer(raw, progress, output, detail, evidence, calls, resume, leaves);
}
extern "C" __declspec(dllexport) std::uint32_t __cdecl RtPlaybackSourceReadCompletedInitializer(
    void* raw, void* progress, void* receipt, std::uint32_t phase, RizPlaybackInitializationInfoV2* output) {
    auto* owner = FindOwner(raw); if (!owner || !progress || !receipt || !output) return 1;
    __try { if (output->version != 2 || output->size != sizeof(*output)) return 1; }
    __except (EXCEPTION_EXECUTE_HANDLER) { return 1; }
    AcquireSRWLockExclusive(&owner->Lock);
    auto result = CompletedInitializerLocked(owner, progress, receipt, phase);
    if (!result) {
        auto value = owner->Initializer->Info; value.receipt = reinterpret_cast<std::uint64_t>(receipt);
        value.blocked = owner->FreshBlocked ? 1u : 0u;
        __try { *output = value; } __except (EXCEPTION_EXECUTE_HANDLER) { result = 1; }
    }
    ReleaseSRWLockExclusive(&owner->Lock); return result;
}
extern "C" __declspec(dllexport) std::uint32_t __cdecl RtPlaybackSourceVerifyCompletedInitializer(
    void* raw, void* progress, void* receipt) {
    auto* owner = FindOwner(raw); if (!owner || !progress || !receipt) return 1;
    AcquireSRWLockExclusive(&owner->Lock);
    const auto result = CompletedInitializerLocked(owner, progress, receipt);
    ReleaseSRWLockExclusive(&owner->Lock); return result;
}

// Private ProgressWatch V1. Included after PlayerWatch in the same source TU.
namespace {
struct LateDestinationAsset {
    std::uint64_t WrapperClass, Asset, AssetClass;
    DestinationUnityIdentity SourceBacking, ClipBacking;
};
struct ProgressWatch {
    Owner* Value; ProgressWatch* Next; ProgressWatch* Expected; PlayerWatch* Player;
    std::uint64_t Ordinal, Progress, Class;
    std::uint32_t Phase; // 1 staged, 2 active, 3 retired; records never reused.
    ProgressResourceState* Resource;
    void* DestinationMethod;
    std::uint64_t DestinationSource, DestinationReference, DestinationClip, DestinationRevision;
    std::uint32_t DestinationSlot;
    RtPlaybackDestinationInitializerReason DestinationReason;
    Initialization* DestinationRecorded;
    Initialization* DestinationPredecessor;
    LateDestinationAsset LateAsset;
};
ProgressWatch* FindProgressWatchLocked(Owner* owner, void* receipt) {
    for (auto* value = owner->ProgressWatchRecords; value; value = value->Next)
        if (value == receipt) return value;
    return nullptr;
}
ProgressWatch* RelevantProgressWatchLocked(Owner* owner, std::uint64_t progress) {
    auto* value = owner->ProgressWatchValue;
    if (!value || value->Phase != 2 || value->Progress != progress) {
        value = owner->PendingProgressWatch;
        if (!value || value->Phase != 1 || value->Progress != progress) return nullptr;
    }
    return value;
}
bool ProgressGraphMatches(const ProgressWatch* watch) {
    __try {
        return watch && PlayerClassMatches(watch->Progress, watch->Class) && watch->Player
            && *reinterpret_cast<const std::uint64_t*>(watch->Progress + 0x38) == watch->Player->Player
            && *reinterpret_cast<const std::uint64_t*>(watch->Progress + 0x28) == watch->Player->AudioSource;
    } __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}
bool ProgressRelevantLocked(Owner* owner, void* self) {
    const auto* watch = RelevantProgressWatchLocked(owner, reinterpret_cast<std::uint64_t>(self));
    if (!watch) return false;
    if (!PlayerClassMatches(watch->Progress, watch->Class)) FaultLocked(owner);
    return true;
}
bool ReadStartProgress(void* self, std::uint64_t* progress) {
    __try {
        if (!self) return false;
        *progress = *reinterpret_cast<const std::uint64_t*>(static_cast<unsigned char*>(self) + 0x20);
        return *progress != 0;
    } __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}
bool StartProgressRelevantLocked(Owner* owner, void* self) {
    std::uint64_t progress{};
    if (!ReadStartProgress(self, &progress)) return false;
    const auto* watch = RelevantProgressWatchLocked(owner, progress);
    if (!watch) return false;
    // The actual body reaches a retained current Progress. A wrong enum class
    // cannot turn that physical attempt into a transparent foreign operation.
    if (!PlayerClassMatches(reinterpret_cast<std::uint64_t>(self), reinterpret_cast<std::uint64_t>(owner->WatchStartClass))
        || !PlayerClassMatches(watch->Progress, watch->Class)) FaultLocked(owner);
    return true;
}
ProgressWatch* ResourceProgressWatchLocked(Owner* owner, std::uint64_t progress) {
    if (auto* watch = RelevantProgressWatchLocked(owner, progress)) return watch;
    auto* watch = owner->DestinationInitializerWatch;
    return watch && watch->Phase == 2 && watch->Progress == progress ? watch : nullptr;
}
void InvalidateDestinationInitializerLocked(Owner* owner, ProgressWatch* watch, RtPlaybackDestinationInitializerReason reason) {
    if (!watch || watch != owner->DestinationInitializerWatch) return;
    if (watch->DestinationReason == RtDestinationInitializerNoReason) watch->DestinationReason = reason;
    auto* actual = watch->DestinationRecorded;
    if (actual && actual == owner->Initializer && actual->Info.phase < 7) actual->Info.phase = 5;
}
void RecordDestinationInitializerLocked(Initialization* value) {
    if (value->DestinationWatch) value->DestinationWatch->DestinationRecorded = value;
}
bool PreviousInitializationAvailableLocked(Owner* owner, const Initialization* previous) {
    return !previous || (!previous->PhysicalInFlight && (previous->Info.phase == 7
        || (previous->Info.phase == 5 && (!owner->Logical || owner->Logical->Initializer != previous))));
}
bool DestinationCanCreateInitializerLocked(Owner* owner, const ProgressWatch* watch) {
    return watch == owner->DestinationInitializerWatch && !watch->DestinationRecorded
        && owner->Initializer == watch->DestinationPredecessor && PreviousInitializationAvailableLocked(owner, owner->Initializer);
}
bool DestinationResourceRelevantLocked(Owner* owner, void* self) {
    auto* watch = owner->DestinationInitializerWatch;
    if (!watch || watch->Phase != 2 || watch->Progress != reinterpret_cast<std::uint64_t>(self)) return false;
    if (!PlayerClassMatches(watch->Progress, watch->Class)) FaultLocked(owner);
    return true;
}
ProgressWatch* LateDestinationSetClipWatchLocked(Owner* owner, void* self) {
    auto* watch = owner->DestinationInitializerWatch;
    return watch && watch->Phase == 2 && watch->LateAsset.Asset && watch->DestinationReason == RtDestinationInitializerNoReason
        && (!watch->DestinationRecorded || watch->DestinationRecorded->Info.phase < 4)
        && watch->DestinationSource == reinterpret_cast<std::uint64_t>(self) ? watch : nullptr;
}
bool StartInitializerRelevantLocked(Owner* owner, Slot* slot, void* self, void* method, ProgressWatch** destination) {
    auto* watch = owner->DestinationInitializerWatch;
    if (!watch) return StartProgressRelevantLocked(owner, self);
    std::uint64_t progress{};
    if (!ReadStartProgress(self, &progress) || progress != watch->Progress
        || watch->DestinationReason != RtDestinationInitializerNoReason) return false;
    if (GetCurrentThreadId() != owner->Thread) {
        InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerThread); return false;
    }
    if (slot->Number != watch->DestinationSlot || (method && method != watch->DestinationMethod)
        || !PlayerClassMatches(reinterpret_cast<std::uint64_t>(self), reinterpret_cast<std::uint64_t>(owner->WatchStartClass))) {
        InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerIdentity); return false;
    }
    int state{}; std::uint64_t source{};
    const auto* actual = watch->DestinationRecorded;
    if (!DestinationInitializerGraphMatchesLocked(owner, watch) || !ReadStart(self, &state, &progress, &source)
        || progress != watch->Progress || source != watch->DestinationSource) {
        InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerResource); return false;
    }
    if (currentScope || owner->InFlight || owner->Flags != RtSourceArmed || owner->Faults
        || (!actual ? (state != 0 || !DestinationCanCreateInitializerLocked(owner, watch))
            : (actual != owner->Initializer || actual->Info.phase != 2
            || owner->Source != actual->Info.sourceFence || owner->Writer != actual->Info.writer
            || owner->Scheduling != actual->Info.scheduling
            || state != 1 || actual->Info.enumerator != reinterpret_cast<std::uint64_t>(self)))) {
        InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerState); return false;
    }
    *destination = watch;
    return true;
}
bool ProgressWatchReadyLocked(Owner* owner, const PlayerWatch* player) {
    if (!owner->WatchProgressClass) return true; // explicitly unconfigured owned fixture scope.
    const auto* value = owner->PendingProgressWatch;
    return value && value->Value == owner && value->Phase == 1 && value->Expected == owner->ProgressWatchValue
        && value->Player == player && value->Class == reinterpret_cast<std::uint64_t>(owner->WatchProgressClass)
        && ProgressGraphMatches(value);
}
bool ProgressWatchOpenedLocked(Owner* owner, const PlayerWatch* player) {
    if (!owner->WatchProgressClass) return true;
    const auto* value = owner->ProgressWatchValue;
    return value && value->Value == owner && value->Phase == 2 && !owner->PendingProgressWatch
        && value->Player == player && value->Class == reinterpret_cast<std::uint64_t>(owner->WatchProgressClass)
        && ProgressGraphMatches(value);
}
void CommitProgressWatchLocked(Owner* owner, PlayerWatch* player) {
    if (!owner->WatchProgressClass) return;
    auto* watch = owner->PendingProgressWatch;
    // The caller holds the same lock and has already checked PlayerWatchReady.
    if (!watch || watch->Player != player) { FaultLocked(owner); return; }
    if (owner->ProgressWatchValue) owner->ProgressWatchValue->Phase = 3;
    watch->Phase = 2; owner->ProgressWatchValue = watch; owner->PendingProgressWatch = nullptr;
}
ProgressWatch* CreateProgressWatchLocked(Owner* owner, std::uint64_t progress, PlayerWatch* player, std::uint32_t phase) {
    if (owner->ProgressWatchOrdinal >= JournalCount) return nullptr;
    auto* watch = new(std::nothrow) ProgressWatch{};
    if (!watch) return nullptr;
    watch->Value = owner; watch->Next = owner->ProgressWatchRecords; watch->Expected = owner->ProgressWatchValue;
    watch->Player = player; watch->Ordinal = ++owner->ProgressWatchOrdinal;
    watch->Progress = progress; watch->Class = reinterpret_cast<std::uint64_t>(owner->WatchProgressClass); watch->Phase = phase;
    if (!AttachProgressResourceLocked(owner, watch)) { delete watch; return nullptr; }
    owner->ProgressWatchRecords = watch;
    return watch;
}
}
std::uint32_t __cdecl RtPlaybackProgressWatchVersion() { return 1; }
int __cdecl RtPlaybackSourceConfigureProgressWatch(void* raw, void* progressClass, void* startClass) {
    auto* owner = FindOwner(raw); if (!owner || !progressClass || !startClass) return 0;
    AcquireSRWLockExclusive(&owner->Lock);
    bool play = false, setter = false, start = false;
    for (const auto& slot : slots) if (slot.OwnerValue == owner && slot.Configured == 1) {
        play |= slot.Role == RtSourceProgressPlay; setter |= slot.Role == RtSourceProgressMusicPlayer; start |= slot.Role == RtSourceProgressStartMoveNext;
    }
    const bool valid = play && setter && start && owner->WatchClass && owner->WatchAudioClass
        && owner->Thread == GetCurrentThreadId() && owner->Flags == RtSourceArmed && !owner->Faults && !owner->InFlight
        && !owner->WatchProgressClass && !owner->WatchStartClass && !owner->Watch && !owner->PendingWatch;
    if (valid) { owner->WatchProgressClass = progressClass; owner->WatchStartClass = startClass; }
    ReleaseSRWLockExclusive(&owner->Lock); return valid ? 1 : 0;
}
int __cdecl RtPlaybackSourceBindHostProgressWatch(void* raw, void* progress, void** receipt) {
    auto* owner = FindOwner(raw); if (!owner || !progress || !receipt) return 0;
    *receipt = nullptr; AcquireSRWLockExclusive(&owner->Lock);
    const bool valid = owner->WatchProgressClass && owner->Thread == GetCurrentThreadId() && owner->Flags == RtSourceArmed
        && !owner->Faults && !owner->InFlight && !owner->Logical && !owner->Watch && !owner->PendingWatch && !owner->FreshBlocked
        && !owner->ProgressWatchValue && !owner->PendingProgressWatch
        && PlayerClassMatches(reinterpret_cast<std::uint64_t>(progress), reinterpret_cast<std::uint64_t>(owner->WatchProgressClass));
    if (valid) {
        auto* watch = CreateProgressWatchLocked(owner, reinterpret_cast<std::uint64_t>(progress), nullptr, 2);
        if (watch) { owner->ProgressWatchValue = watch; *receipt = watch; }
    }
    ReleaseSRWLockExclusive(&owner->Lock); return *receipt ? 1 : 0;
}
int __cdecl RtPlaybackSourceStageProgressWatch(void* raw, void* progress, void* playerReceipt, void** receipt) {
    auto* owner = FindOwner(raw); if (!owner || !progress || !playerReceipt || !receipt) return 0;
    *receipt = nullptr; AcquireSRWLockExclusive(&owner->Lock);
    auto* player = FindPlayerWatchLocked(owner, playerReceipt);
    ProgressWatch candidate{}; candidate.Player = player; candidate.Progress = reinterpret_cast<std::uint64_t>(progress);
    candidate.Class = reinterpret_cast<std::uint64_t>(owner->WatchProgressClass);
    auto* previousPending = owner->PendingProgressWatch;
    const bool backingReplace = previousPending && player && player->ReplacedPending
        && previousPending->Value == owner && previousPending->Phase == 1
        && previousPending->Player == player->ReplacedPending
        && previousPending->Progress == candidate.Progress && previousPending->Class == candidate.Class
        && UnityBackingPendingProgressReplaceLocked(owner, previousPending, player, candidate.Progress);
    const bool replacePending = previousPending
        && (ResourcePendingProgressReplaceLocked(owner, previousPending, player, candidate.Progress) || backingReplace
            || LowerPitchPendingProgressReplaceLocked(owner, previousPending, player, candidate.Progress)
            || AudioPendingProgressReplaceLocked(owner, previousPending, player, candidate.Progress));
    const auto* initializer = owner->Logical ? owner->Logical->Initializer : nullptr;
    const bool valid = owner->WatchProgressClass && owner->Thread == GetCurrentThreadId() && owner->Flags == RtSourceArmed
        && !owner->Faults && !owner->InFlight && player && player == owner->PendingWatch && player->Phase == 1
        && (!previousPending || replacePending) && ProgressGraphMatches(&candidate)
        && (!initializer || !initializer->ResumeHandoff
            || (candidate.Progress == initializer->Info.progress && DestinationResumeBaselineLocked(owner, initializer)));
    if (valid) {
        auto* watch = CreateProgressWatchLocked(owner, candidate.Progress, player, 1);
        if (watch) {
            if (replacePending) previousPending->Phase = 3;
            owner->PendingProgressWatch = watch; *receipt = watch;
        }
    }
    ReleaseSRWLockExclusive(&owner->Lock); return *receipt ? 1 : 0;
}
int __cdecl RtPlaybackSourceReadProgressWatch(void* raw, void* receipt, RtPlaybackProgressWatchInfoV1* info) {
    auto* owner = FindOwner(raw); if (!owner || !info || info->Version != 1 || info->Size != sizeof(*info)) return 0;
    AcquireSRWLockShared(&owner->Lock); const auto* watch = FindProgressWatchLocked(owner, receipt);
    if (watch) *info = RtPlaybackProgressWatchInfoV1{1, sizeof(*info), watch->Phase,
        owner->ProgressWatchValue == watch && watch->Phase == 2 ? 1u : 0u,
        reinterpret_cast<std::uint64_t>(owner), owner->Epoch, reinterpret_cast<std::uint64_t>(watch), watch->Ordinal,
        watch->Progress, watch->Class, reinterpret_cast<std::uint64_t>(watch->Expected), reinterpret_cast<std::uint64_t>(watch->Player),
        watch->Player ? watch->Player->Player : 0, watch->Player ? watch->Player->AudioSource : 0};
    ReleaseSRWLockShared(&owner->Lock); return watch ? 1 : 0;
}
int __cdecl RtPlaybackSourceRetireProgressWatch(void* raw, void* receipt) {
    auto* owner = FindOwner(raw); if (!owner) return 0;
    AcquireSRWLockExclusive(&owner->Lock); auto* watch = FindProgressWatchLocked(owner, receipt);
    bool valid = watch && owner->Thread == GetCurrentThreadId();
    if (valid && watch->Phase != 3) {
        valid = !owner->InFlight && !(owner->Flags & RtSourceUnknown) && !owner->Faults;
        if (valid && owner->DestinationInitializerWatch == watch && watch->DestinationRecorded
            && owner->Logical && owner->Logical->Initializer == watch->DestinationRecorded
            && watch->DestinationRecorded->Info.phase == 6) valid = false;
        if (valid) {
            watch->Phase = 3;
            if (owner->PendingProgressWatch == watch) owner->PendingProgressWatch = nullptr;
            if (owner->DestinationInitializerWatch == watch) owner->DestinationInitializerWatch = nullptr;
            RetireProgressResourceWatchLocked(owner, watch);
            // The active pointer remains an immutable predecessor. A late
            // retirement never clears a newer owner's progress record.
        }
    }
    ReleaseSRWLockExclusive(&owner->Lock); return valid ? 1 : 0;
}

// Private Progress resource V1, included in the Source helper TU after watches.
// Owner.Lock covers classification, revision, initializer binding and source-
// open consumption. Reference pointer bits are never dereferenced here: only
// an actual retained Progress watch lends access to its +0x30 reference field.
namespace {
struct ProgressResourceState {
    Owner* Value;
    std::uint64_t Identity, Progress, Class, Revision;
};
struct ProgressResourceTicket {
    Owner* Value;
    ProgressResourceTicket* Next;
    ProgressResourceState* Resource;
    ProgressWatch* Watch;
    Initialization* Initializer;
    std::uint64_t Ordinal, Revision, Reference;
    std::uint32_t Phase;
};
bool ReadProgressReference(const ProgressWatch* watch, std::uint64_t* reference) {
    __try {
        if (!watch || !PlayerClassMatches(watch->Progress, watch->Class)) return false;
        *reference = *reinterpret_cast<const std::uint64_t*>(watch->Progress + 0x30);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}
bool ReadLateDestinationAsset(const ProgressWatch* watch, std::uint64_t* clip, bool requireLoaded) {
    const auto wrapper = watch->DestinationReference;
    const auto& asset = watch->LateAsset;
    __try {
        if (!PlayerClassMatches(wrapper, asset.WrapperClass) || !PlayerClassMatches(asset.Asset, asset.AssetClass)
            || *reinterpret_cast<const std::uint64_t*>(wrapper + 0x10) != asset.Asset
            || *reinterpret_cast<const std::uint8_t*>(wrapper + 0x18) != 0
            || *reinterpret_cast<const std::int32_t*>(asset.Asset + 0x18) <= 0
            || *reinterpret_cast<const std::uint8_t*>(asset.Asset + 0x49) != 0
            || (requireLoaded && *reinterpret_cast<const std::uint8_t*>(asset.Asset + 0x48) != 1)) return false;
        *clip = *reinterpret_cast<const std::uint64_t*>(asset.Asset + 0x38);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}
bool LateDestinationGraphMatchesLocked(Owner* owner, const ProgressWatch* watch) {
    const auto& asset = watch->LateAsset;
    std::uint64_t clip{};
    DestinationUnityIdentity sourceBacking{}, clipBacking{};
    if (!ReadLateDestinationAsset(watch, &clip, watch->DestinationClip != 0)
        || !ReadDestinationUnityIdentityLocked(owner, watch->DestinationSource,
            reinterpret_cast<std::uint64_t>(owner->WatchAudioClass), &sourceBacking)
        || !sourceBacking.Matches(asset.SourceBacking)) return false;
    return !watch->DestinationClip || (clip == watch->DestinationClip
        && ReadDestinationUnityIdentityLocked(owner, clip, owner->UnityClipClass, &clipBacking)
        && clipBacking.Matches(asset.ClipBacking));
}
bool DestinationInitializerGraphMatchesLocked(Owner* owner, const ProgressWatch* watch) {
    if (!watch || owner->DestinationInitializerWatch != watch || watch->Phase != 2
        || watch->DestinationReason != RtDestinationInitializerNoReason || !watch->Resource
        || watch->Resource->Revision != watch->DestinationRevision
        || !PlayerClassMatches(watch->DestinationSource, reinterpret_cast<std::uint64_t>(owner->WatchAudioClass))) return false;
    __try {
        std::uint64_t resource{};
        return ReadProgressReference(watch, &resource) && resource == watch->DestinationReference
            && *reinterpret_cast<const std::uint64_t*>(watch->Progress + 0x28) == watch->DestinationSource
            && (watch->LateAsset.Asset ? LateDestinationGraphMatchesLocked(owner, watch)
                : PlayerClassMatches(watch->DestinationClip, owner->UnityClipClass));
    } __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}
bool DestinationInitializerClipMatchesLocked(Owner* owner, const ProgressWatch* watch, std::uint64_t clip) {
    return DestinationInitializerGraphMatchesLocked(owner, watch) && clip == watch->DestinationClip;
}
void SampleLateDestinationClipLocked(Owner* owner, Scope* scope) {
    auto* watch = scope->DestinationWatch;
    if (!watch || !watch->LateAsset.Asset) return;
    std::uint64_t clip{}, loaded{};
    DestinationUnityIdentity backing{};
    if (!DestinationInitializerGraphMatchesLocked(owner, watch) || !ReadLateDestinationAsset(watch, &clip, false)) {
        InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerResource);
    } else if (!clip) {
        InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerMissingClip);
    } else if (!ReadLateDestinationAsset(watch, &loaded, true) || loaded != clip) {
        InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerResource);
    } else if (!ReadDestinationUnityIdentityLocked(owner, clip, owner->UnityClipClass, &backing)) {
        InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerWrongClip);
    } else {
        // This pointer only survives the authenticated Before scope. It cannot
        // be consumed by the actual child until a separately rooted read agrees.
        scope->LateDestinationExpectedClip = clip;
        scope->LateDestinationExpectedBacking = backing;
    }
}
bool AttachProgressResourceLocked(Owner* owner, ProgressWatch* watch) {
    if (!owner->ResourceEnabled) return true; // explicit historical owned profile.
    const auto* retained = ResourceProgressWatchLocked(owner, watch->Progress);
    if (retained && retained->Resource && retained->Class == watch->Class) {
        // A host->source or active->pending handoff of the SAME retained root
        // shares the state, even though the private watch receipt changes.
        watch->Resource = retained->Resource;
        return true;
    }
    if (owner->ResourceStateOrdinal == UINT64_MAX) { FaultLocked(owner); return false; }
    auto* state = new(std::nothrow) ProgressResourceState{};
    if (!state) return false;
    state->Value = owner; state->Identity = ++owner->ResourceStateOrdinal;
    state->Progress = watch->Progress; state->Class = watch->Class; state->Revision = 1;
    watch->Resource = state;
    return true;
}
ProgressResourceTicket* FindProgressResourceTicketLocked(Owner* owner, void* receipt) {
    for (auto* value = owner->ResourceTickets; value; value = value->Next)
        if (value == receipt) return value;
    return nullptr;
}
bool ResourceStateMatchesLocked(Owner* owner, const ProgressResourceState* state,
    std::uint64_t revision, std::uint64_t reference) {
    if (!state || state->Value != owner || state->Revision != revision) return false;
    const auto* watch = ResourceProgressWatchLocked(owner, state->Progress);
    std::uint64_t actual{};
    return watch && watch->Value == owner && watch->Resource == state && watch->Class == state->Class
        && ReadProgressReference(watch, &actual) && actual == reference;
}
bool InitializationResourceMatchesLocked(Owner* owner, const Initialization* value) {
    return !owner->ResourceEnabled || (value
        && ResourceStateMatchesLocked(owner, value->Resource, value->ResourceRevision, value->ResourceReference));
}
bool SnapshotInitializationResourceLocked(Owner* owner, Initialization* value) {
    if (!owner->ResourceEnabled) return true;
    const auto* watch = ResourceProgressWatchLocked(owner, value->Info.progress);
    std::uint64_t reference{};
    if (!watch || !watch->Resource || !ReadProgressReference(watch, &reference)) return false;
    value->Resource = watch->Resource; value->ResourceRevision = watch->Resource->Revision;
    value->ResourceReference = reference;
    return true;
}
bool ResourceTicketCurrentLocked(Owner* owner, const ProgressResourceTicket* ticket) {
    return ticket && ticket->Value == owner && (ticket->Phase == 1 || ticket->Phase == 2)
        && owner->Flags == RtSourceArmed && !owner->Faults
        && ResourceStateMatchesLocked(owner, ticket->Resource, ticket->Revision, ticket->Reference)
        && (!ticket->Initializer || (ticket->Initializer == owner->Initializer
            && ticket->Initializer->ResourceTicket == ticket && ticket->Initializer->Info.phase < 7
            && ticket->Initializer->Info.phase != 5 && InitializationResourceMatchesLocked(owner, ticket->Initializer)));
}
bool InitializationResourceReadyLocked(Owner* owner, const Initialization* value) {
    if (!owner->ResourceEnabled) return true;
    const auto* ticket = value ? value->ResourceTicket : nullptr;
    return value && value == owner->Initializer && !value->PhysicalInFlight
        && ticket && ticket->Phase == 2 && ticket->Initializer == value
        && ticket->Resource == value->Resource && ticket->Revision == value->ResourceRevision
        && ticket->Reference == value->ResourceReference && ResourceTicketCurrentLocked(owner, ticket);
}
bool ResourcePendingPlayerReplaceLocked(Owner* owner, const PlayerWatch* pending) {
    const auto* gate = owner->Logical;
    const auto* fresh = owner->Initializer;
    const auto* prior = pending ? pending->ResourceInitializer : nullptr;
    const auto* progress = owner->PendingProgressWatch;
    return owner->ResourceEnabled && pending && pending->Value == owner && pending == owner->PendingWatch
        && pending->Phase == 1 && pending->Gate == gate && gate && gate->Closed && fresh
        && gate->Initializer == fresh && fresh->Info.phase == 6 && InitializationResourceReadyLocked(owner, fresh)
        && prior && prior != fresh && prior->ResourceInvalidated && prior->Info.phase == 5 && !prior->PhysicalInFlight
        && prior->Info.ordinal < fresh->Info.ordinal
        && (!progress || (progress->Value == owner && progress->Phase == 1 && progress->Player == pending
            && progress->Resource == fresh->Resource && progress->Progress == fresh->Info.progress));
}
bool ResourcePendingProgressReplaceLocked(Owner* owner, const ProgressWatch* pending,
    const PlayerWatch* player, std::uint64_t progress) {
    const auto* fresh = owner->Initializer;
    const auto* replaced = player ? player->ReplacedPending : nullptr;
    const auto* prior = replaced ? replaced->ResourceInitializer : nullptr;
    return owner->ResourceEnabled && pending && pending->Value == owner && pending == owner->PendingProgressWatch
        && pending->Phase == 1 && player && player->Value == owner && player == owner->PendingWatch && player->Phase == 1
        && replaced && replaced->Phase == 3 && pending->Player == replaced
        && prior && prior->ResourceInvalidated && prior->Info.phase == 5 && !prior->PhysicalInFlight
        && fresh && owner->Logical && owner->Logical->Closed && owner->Logical->Initializer == fresh
        && player->ResourceInitializer == fresh && fresh->Info.phase == 6 && InitializationResourceReadyLocked(owner, fresh)
        && fresh->Info.ordinal > prior->Info.ordinal && fresh->Info.progress == progress
        && pending->Progress == progress && pending->Resource == fresh->Resource;
}
void ConsumeInitializationResourceLocked(Owner* owner, Initialization* value) {
    if (!owner->ResourceEnabled || !value) return;
    // Called only after the original joint Commit succeeded under Owner.Lock.
    // The resulting current AudioClip authority no longer depends on this
    // future-resource credential, so later +30 writes cannot revoke it.
    if (!InitializationResourceReadyLocked(owner, value)) { FaultLocked(owner); return; }
    value->ResourceTicket->Phase = 3;
}
void InvalidateProgressResourceLocked(Owner* owner, ProgressResourceState* state) {
    for (auto* ticket = owner->ResourceTickets; ticket; ticket = ticket->Next)
        if (ticket->Resource == state && (ticket->Phase == 1 || ticket->Phase == 2)) ticket->Phase = 4;
    auto* value = owner->Initializer;
    if (value && value->Resource == state && value->Info.phase < 7) {
        if (value->Info.phase != 5) value->ResourceInvalidated = true;
        value->Info.phase = 5;
        // FreshBlocked remains until a genuinely new actual Start completes.
        // Neither this invalidation nor zero-inflight issues completion.
    }
}
void AdvanceProgressResourceLocked(Owner* owner, void* self) {
    auto* watch = ResourceProgressWatchLocked(owner, reinterpret_cast<std::uint64_t>(self));
    if (!watch || !watch->Resource) { FaultLocked(owner); return; }
    auto* state = watch->Resource;
    if (state->Revision == UINT64_MAX) FaultLocked(owner); else ++state->Revision;
    // Every relevant observed attempt invalidates BEFORE the original store,
    // including same/null/ABA values, worker calls, and stores that later throw.
    InvalidateProgressResourceLocked(owner, state);
    InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerResource);
}
void RetireProgressResourceWatchLocked(Owner* owner, const ProgressWatch* watch) {
    if (!owner->ResourceEnabled || !watch->Resource) return;
    const auto* current = ResourceProgressWatchLocked(owner, watch->Progress);
    if (!current || current->Resource != watch->Resource)
        InvalidateProgressResourceLocked(owner, watch->Resource);
}
bool BindInitializationResourceLocked(Owner* owner, ProgressResourceTicket* ticket) {
    auto* scope = currentScope;
    auto* value = owner->Initializer;
    if (!ResourceTicketCurrentLocked(owner, ticket) || !value || value->Info.phase != 1
        || !scope || !scope->CallbackActive || scope->SuppressObserver || scope->OwnerValue != owner
        || scope->InitializerValue != value || scope->Frame.Role != RtSourceProgressStartMoveNext
        || scope->Frame.Stage != RtSourceBefore || scope->Frame.ParentSequence || scope->Frame.Depth != 1
        || scope->Frame.Sequence != value->Info.yieldSequence || scope->Frame.Token != value->Info.yieldToken
        || ticket->Resource != value->Resource || ticket->Revision != value->ResourceRevision
        || ticket->Reference != value->ResourceReference) return false;
    if (ticket->Phase == 2) return ticket->Initializer == value && value->ResourceTicket == ticket;
    if (ticket->Phase != 1 || ticket->Initializer || value->ResourceTicket) return false;
    ticket->Initializer = value; ticket->Phase = 2; value->ResourceTicket = ticket;
    return true;
}
void ProgressResourceInformationLocked(Owner* owner, const ProgressResourceTicket* ticket,
    RtPlaybackProgressResourceInfoV1* info) {
    const auto* state = ticket->Resource;
    *info = RtPlaybackProgressResourceInfoV1{1, sizeof(*info), ticket->Phase,
        ResourceTicketCurrentLocked(owner, ticket) ? 1u : 0u,
        reinterpret_cast<std::uint64_t>(owner), owner->Epoch, reinterpret_cast<std::uint64_t>(ticket), ticket->Ordinal,
        reinterpret_cast<std::uint64_t>(ticket->Watch), state->Progress, state->Class, state->Identity,
        ticket->Revision, ticket->Reference, reinterpret_cast<std::uint64_t>(ticket->Initializer),
        ticket->Initializer ? ticket->Initializer->Info.ordinal : 0};
}
}
std::uint32_t __cdecl RtPlaybackProgressResourceVersion() { return 1; }
static int BindDestinationInitializer(void* raw, std::uint64_t epoch, std::uint32_t startSlot,
    void* expectedStartMethod, void* progress, void* source, void* reference, void* clip, LateDestinationAsset late, void** receipt) {
    auto* owner = FindOwner(raw);
    if (!receipt) return 0;
    __try { *receipt = nullptr; } __except (EXCEPTION_EXECUTE_HANDLER) { return 0; }
    if (!owner || startSlot >= SlotCount || !expectedStartMethod || !progress || !source || !reference
        || (!late.Asset && !clip)) return 0;
    AcquireSRWLockExclusive(&owner->Lock);
    const auto& slot = slots[startSlot];
    auto* previous = owner->Initializer;
    const auto* priorProgress = owner->ProgressWatchValue;
    const auto progressId = reinterpret_cast<std::uint64_t>(progress);
    ProgressWatch candidate{}; candidate.Progress = progressId;
    candidate.Class = reinterpret_cast<std::uint64_t>(owner->WatchProgressClass);
    candidate.DestinationReference = reinterpret_cast<std::uint64_t>(reference);
    candidate.LateAsset = late;
    std::uint64_t actualReference{};
    int result = 0;
    if (owner->Epoch == epoch && owner->Thread == GetCurrentThreadId() && owner->Flags == RtSourceArmed
        && !owner->Faults && !owner->InFlight && !currentScope && owner->ResourceEnabled && owner->StartClipCaller
        && slot.Configured == 1 && slot.OwnerValue == owner && slot.Kind == RtSourceBooleanReturn0
        && slot.Role == RtSourceProgressStartMoveNext && owner->WatchStartClass
        // Fresh root retirement keeps the old record as an identity only.
        && priorProgress && priorProgress->Value == owner && (priorProgress->Phase == 2 || priorProgress->Phase == 3)
        && priorProgress->Progress != progressId
        && !owner->DestinationInitializerWatch && !owner->PendingProgressWatch && !owner->PendingWatch
        && PreviousInitializationAvailableLocked(owner, previous)
        && PlayerClassMatches(reinterpret_cast<std::uint64_t>(source), reinterpret_cast<std::uint64_t>(owner->WatchAudioClass))
        && ReadProgressReference(&candidate, &actualReference) && actualReference == candidate.DestinationReference) {
        __try {
            std::uint64_t currentClip{};
            const bool validAsset = late.Asset
                ? ReadLateDestinationAsset(&candidate, &currentClip, false) && !currentClip
                    && ReadDestinationUnityIdentityLocked(owner, reinterpret_cast<std::uint64_t>(source),
                        reinterpret_cast<std::uint64_t>(owner->WatchAudioClass), &late.SourceBacking)
                : PlayerClassMatches(reinterpret_cast<std::uint64_t>(clip), owner->UnityClipClass);
            if (validAsset && *reinterpret_cast<void* const*>(progressId + 0x28) == source) {
                auto* watch = CreateProgressWatchLocked(owner, progressId, nullptr, 2);
                if (watch) {
                    watch->DestinationMethod = expectedStartMethod; watch->DestinationSlot = startSlot;
                    watch->DestinationSource = reinterpret_cast<std::uint64_t>(source);
                    watch->DestinationReference = actualReference; watch->DestinationClip = reinterpret_cast<std::uint64_t>(clip);
                    watch->DestinationRevision = watch->Resource->Revision;
                    watch->DestinationPredecessor = previous;
                    watch->LateAsset = late;
                    *receipt = watch;
                    owner->DestinationInitializerWatch = watch; result = 1;
                }
            }
        } __except (EXCEPTION_EXECUTE_HANDLER) { result = 0; }
    }
    ReleaseSRWLockExclusive(&owner->Lock); return result;
}
int __cdecl RtPlaybackSourceBindDestinationInitializerV1(void* raw, std::uint64_t epoch, std::uint32_t startSlot,
    void* expectedStartMethod, void* progress, void* source, void* reference, void* clip, void** receipt) {
    return BindDestinationInitializer(raw, epoch, startSlot, expectedStartMethod, progress, source, reference, clip, {}, receipt);
}
int __cdecl RtPlaybackSourceBindLateDestinationInitializerV1(void* raw, std::uint64_t epoch, std::uint32_t startSlot,
    void* expectedStartMethod, void* progress, void* source, void* wrapper, void* wrapperClass, void* asset, void* assetClass, void** receipt) {
    const LateDestinationAsset late{reinterpret_cast<std::uint64_t>(wrapperClass),
        reinterpret_cast<std::uint64_t>(asset), reinterpret_cast<std::uint64_t>(assetClass), {}, {}};
    return BindDestinationInitializer(raw, epoch, startSlot, expectedStartMethod, progress, source, wrapper, nullptr, late, receipt);
}
int __cdecl RtPlaybackSourceBindLateDestinationClipV1(void* raw, void* receipt, std::uint64_t sequence,
    std::uint64_t token, void* rootedExpectedClip) {
    auto* owner = FindOwner(raw);
    if (!owner || owner->Thread != GetCurrentThreadId() || !receipt || !sequence || !token || !rootedExpectedClip) return 0;
    AcquireSRWLockExclusive(&owner->Lock);
    auto* watch = FindProgressWatchLocked(owner, receipt);
    auto* scope = currentScope;
    auto* value = owner->Initializer;
    const auto expected = reinterpret_cast<std::uint64_t>(rootedExpectedClip);
    int result = 0;
    if (watch && watch == owner->DestinationInitializerWatch && watch->LateAsset.Asset && !watch->DestinationClip
        && value && value == watch->DestinationRecorded && value->Info.phase == 3 && value->PhysicalInFlight == 1
        && scope && scope->CallbackActive && !scope->SuppressObserver && scope->OwnerValue == owner
        && scope->InitializerValue == value && scope->DestinationWatch == watch && scope->Frame.Stage == RtSourceBefore
        && scope->Frame.Role == RtSourceProgressStartMoveNext && !scope->Frame.ParentSequence && scope->Frame.Depth == 1
        && scope->Frame.Sequence == sequence && scope->Frame.Token == token
        && value->Info.finalSequence == sequence && value->Info.finalToken == token) {
        auto* ticket = value->ResourceTicket;
        std::uint64_t currentClip{};
        DestinationUnityIdentity backing{};
        if (owner->InFlight != 1 || owner->Writer != value->EntryWriter || owner->Source != value->EntrySource
            || owner->Scheduling != value->EntryScheduling
            || !ticket || ticket->Phase != 2 || ticket->Initializer != value || !ResourceTicketCurrentLocked(owner, ticket)
            || !DestinationInitializerGraphMatchesLocked(owner, watch) || !ReadLateDestinationAsset(watch, &currentClip, true)) {
            InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerResource);
        } else if (!scope->LateDestinationExpectedClip || currentClip != expected || scope->LateDestinationExpectedClip != expected
            || !ReadDestinationUnityIdentityLocked(owner, expected, owner->UnityClipClass, &backing)
            || !backing.Matches(scope->LateDestinationExpectedBacking)
            || !ReadLateDestinationAsset(watch, &currentClip, true) || currentClip != expected) {
            InvalidateDestinationInitializerLocked(owner, watch, RtDestinationInitializerWrongClip);
        } else {
            watch->LateAsset.ClipBacking = backing;
            watch->DestinationClip = expected;
            result = 1;
        }
    }
    ReleaseSRWLockExclusive(&owner->Lock); return result;
}
int __cdecl RtPlaybackSourceReadDestinationInitializerV1(void* raw, void* receipt,
    RtPlaybackDestinationInitializerInfoV1* output) {
    auto* owner = FindOwner(raw); if (!owner || !receipt || !output) return 0;
    __try { if (output->Version != 1 || output->Size != sizeof(*output)) return 0; }
    __except (EXCEPTION_EXECUTE_HANDLER) { return 0; }
    AcquireSRWLockShared(&owner->Lock);
    const auto* watch = FindProgressWatchLocked(owner, receipt);
    int result = 0;
    if (owner->Thread == GetCurrentThreadId() && watch && watch->DestinationMethod) {
        const auto* value = watch->DestinationRecorded;
        const RtPlaybackDestinationInitializerInfoV1 snapshot{1, sizeof(snapshot), value ? value->Info.phase : 0,
            watch->DestinationReason, owner->Epoch, watch->Progress, value ? value->Info.enumerator : 0,
            value ? value->Info.ordinal : 0, value ? value->Info.childSequence : 0, watch->DestinationSource, watch->DestinationClip};
        __try { *output = snapshot; result = 1; }
        __except (EXCEPTION_EXECUTE_HANDLER) { result = 0; }
    }
    ReleaseSRWLockShared(&owner->Lock); return result;
}
int __cdecl RtPlaybackSourceReadProgressResource(void* raw, void* receipt, RtPlaybackProgressResourceInfoV1* info) {
    auto* owner = FindOwner(raw);
    if (!owner || !info || info->Version != 1 || info->Size != sizeof(*info)) return 0;
    AcquireSRWLockExclusive(&owner->Lock);
    auto* watch = FindProgressWatchLocked(owner, receipt); std::uint64_t reference{};
    const bool live = owner->ResourceEnabled && owner->Thread == GetCurrentThreadId() && owner->Flags == RtSourceArmed
        && !owner->Faults && watch && watch->Value == owner && watch->Resource
        && ((owner->ProgressWatchValue == watch && watch->Phase == 2) || (owner->PendingProgressWatch == watch && watch->Phase == 1)
            || DestinationInitializerGraphMatchesLocked(owner, watch));
    const bool valid = live && ReadProgressReference(watch, &reference);
    if (live && !valid) FaultLocked(owner);
    if (valid) *info = RtPlaybackProgressResourceInfoV1{1, sizeof(*info), 0, 1,
        reinterpret_cast<std::uint64_t>(owner), owner->Epoch, 0, 0, reinterpret_cast<std::uint64_t>(watch),
        watch->Progress, watch->Class, watch->Resource->Identity, watch->Resource->Revision, reference, 0, 0};
    ReleaseSRWLockExclusive(&owner->Lock); return valid ? 1 : 0;
}
int __cdecl RtPlaybackSourceStageProgressResource(void* raw, void* receipt, std::uint64_t revision,
    void* rootedReference, void** output) {
    auto* owner = FindOwner(raw); if (!owner || !output) return 0;
    *output = nullptr; AcquireSRWLockExclusive(&owner->Lock);
    auto* watch = FindProgressWatchLocked(owner, receipt);
    const bool live = owner->ResourceEnabled && owner->Thread == GetCurrentThreadId() && owner->Flags == RtSourceArmed
        && !owner->Faults && watch && watch->Value == owner && watch->Resource
        && ((owner->ProgressWatchValue == watch && watch->Phase == 2) || (owner->PendingProgressWatch == watch && watch->Phase == 1)
            || DestinationInitializerGraphMatchesLocked(owner, watch));
    const bool valid = live && ResourceStateMatchesLocked(owner, watch->Resource, revision, reinterpret_cast<std::uint64_t>(rootedReference))
        && owner->ResourceTicketOrdinal != UINT64_MAX;
    if (valid) {
        auto* ticket = new(std::nothrow) ProgressResourceTicket{};
        if (ticket) {
            ticket->Value = owner; ticket->Next = owner->ResourceTickets; ticket->Resource = watch->Resource; ticket->Watch = watch;
            ticket->Ordinal = ++owner->ResourceTicketOrdinal; ticket->Revision = revision;
            ticket->Reference = reinterpret_cast<std::uint64_t>(rootedReference); ticket->Phase = 1;
            owner->ResourceTickets = ticket;
            // A staged future record gains initializer authority only through
            // the exact actual Start state0 Before callback. Outside that TLS
            // context Stage issues a future credential with no source authority.
            BindInitializationResourceLocked(owner, ticket);
            *output = ticket;
        }
    }
    ReleaseSRWLockExclusive(&owner->Lock); return *output ? 1 : 0;
}
int __cdecl RtPlaybackSourceReadProgressResourceTicket(void* raw, void* receipt, RtPlaybackProgressResourceInfoV1* info) {
    auto* owner = FindOwner(raw); if (!owner || !info || info->Version != 1 || info->Size != sizeof(*info)) return 0;
    AcquireSRWLockShared(&owner->Lock); const auto* ticket = FindProgressResourceTicketLocked(owner, receipt);
    // Always readable after invalidation/Unknown/withdrawal for owner drain.
    if (ticket) ProgressResourceInformationLocked(owner, ticket, info);
    ReleaseSRWLockShared(&owner->Lock); return ticket ? 1 : 0;
}
int __cdecl RtPlaybackSourceBindInitializationResource(void* raw, void* receipt) {
    auto* owner = FindOwner(raw); if (!owner) return 0;
    AcquireSRWLockExclusive(&owner->Lock); auto* ticket = FindProgressResourceTicketLocked(owner, receipt);
    const bool valid = owner->Thread == GetCurrentThreadId() && BindInitializationResourceLocked(owner, ticket);
    ReleaseSRWLockExclusive(&owner->Lock); return valid ? 1 : 0;
}
int __cdecl RtPlaybackSourceRetireProgressResource(void* raw, void* receipt) {
    auto* owner = FindOwner(raw); if (!owner) return 0;
    AcquireSRWLockExclusive(&owner->Lock); auto* ticket = FindProgressResourceTicketLocked(owner, receipt);
    bool valid = ticket && owner->Thread == GetCurrentThreadId();
    if (valid && ticket->Phase != 5) {
        // Normal group withdrawal permanently removes source authority, but
        // known physical exit still permits the retained reference to drain.
        // Unknown/faulted owners keep every outstanding resource obligation.
        valid = !(owner->Flags & RtSourceUnknown) && !owner->Faults && !owner->InFlight
            && (!ticket->Initializer || !ticket->Initializer->PhysicalInFlight);
        if (valid) {
            if (ticket->Initializer && ticket->Phase == 2 && ticket->Initializer->Info.phase < 7)
                ticket->Initializer->Info.phase = 5;
            ticket->Phase = 5;
        }
    }
    ReleaseSRWLockExclusive(&owner->Lock); return valid ? 1 : 0;
}
std::uint32_t __cdecl RtPlaybackSourceRetryResourceInitialization(void* raw, void* prior, void* fresh,
    std::uint32_t action, void* request) {
    LogicalGate* gate = nullptr;
    for (auto& owner : owners) if (owner.Logical && owner.Logical == raw) { gate = owner.Logical; break; }
    if (!gate || !prior || !fresh || !request || (action != 12 && action != 13)) return 1;
    auto* owner = gate->Value; AcquireSRWLockExclusive(&owner->Lock);
    const auto* predecessor = gate->Initializer;
    auto* candidate = owner->Initializer; std::uint32_t result = 0;
    if (!owner->ResourceEnabled || owner->Flags != RtSourceArmed || owner->Faults || owner->Thread != GetCurrentThreadId()) result = 3;
    else if (!gate->Closed || !owner->FreshBlocked || !predecessor || predecessor != prior
        || predecessor == candidate || !predecessor->ResourceInvalidated || predecessor->Info.phase != 5
        || !candidate || candidate != fresh || candidate->Info.phase != 4) result = 2;
    else if (owner->InFlight || predecessor->PhysicalInFlight || candidate->PhysicalInFlight
        || owner->Writer != candidate->Info.writer || owner->Source != candidate->Info.sourceFence
        || owner->Scheduling != candidate->Info.scheduling || !ReadFinalGraph(candidate)
        || !InitializationResourceReadyLocked(owner, candidate)) result = 8;
    else {
        const RizLogicalSourceSnapshot snapshot{reinterpret_cast<std::uint64_t>(owner), owner->Epoch,
            owner->Entered, owner->Exited, owner->InFlight, owner->Writer, owner->Source, owner->Scheduling,
            reinterpret_cast<std::uint64_t>(candidate), candidate->Info.player, candidate->Info.source, candidate->Info.clip};
        result = gate->Commit(gate->Context, gate, action, &snapshot, request);
        if (!result) { gate->Initializer = candidate; candidate->Info.phase = 6; }
    }
    ReleaseSRWLockExclusive(&owner->Lock); return result;
}

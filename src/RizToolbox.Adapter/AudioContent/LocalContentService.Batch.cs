using RizToolbox.Sdk;

namespace RizToolbox.Adapter.AudioContent;

internal sealed partial class LocalContentService
{
    internal ILocalContentBatchProviderService BatchForPlugin(IPluginContext context)
    {
        _main.VerifyAccess();
        return new BatchView(this,context,context.Own(new Gate(context)));
    }

    private Result<ILocalContentBatchRegistration> RegisterBatch(IPluginContext context,Gate gate,
        IReadOnlyList<LocalContentRequest> requests,CancellationToken token)
    {
        var result=RegisterTransaction(context,gate,requests,token,AudioContentCapabilityIds.LocalContentBatch,false);
        return result.Success?Result<ILocalContentBatchRegistration>.Ok(result.Value!):Result<ILocalContentBatchRegistration>.Fail(result.Error!);
    }
    private Result<BatchRegistration> RegisterTransaction(IPluginContext context,Gate gate,
        IReadOnlyList<LocalContentRequest> requests,CancellationToken token,string capabilityId,bool single,
        BatchPlan? plan = null, PreparedBatch? prepared = null)
    {
        Result<BatchRegistration> FailBatch(ErrorCode code,string message)
            =>Result<BatchRegistration>.Fail(new(code,message,capabilityId));
        var guard=Guard(gate);
        if(guard is not null)return FailBatch(guard.Code,guard.Message);
        _busy=true;
        var pending=new List<Entry>();
        Entry[] stagedEntries=Array.Empty<Entry>();
        BatchRegistration? ownedRegistration=null;
        var committed=false;
        Result<BatchRegistration> Attempt()
        {
            token.ThrowIfCancellationRequested();
            if (plan is null)
            {
                var planned = PlanBatch(context.PluginId, requests, capabilityId);
                if (!planned.Success) return Result<BatchRegistration>.Fail(planned.Error!);
                plan = planned.Value!;
            }
            var copied = plan.Requests;
            var count = copied.Length;
            var entries = stagedEntries = plan.Entries;
            if (prepared is not null)
            {
                if (plan.Owner != context.PluginId || prepared.Roots != _files.Capture(plan.Owner, copied))
                    return FailBatch(ErrorCode.ContentInvalid, "The approved content directory changed during preparation.");
                if (entries.Any(x => _published.ContainsKey(x.Snapshot.Content)))
                    return FailBatch(ErrorCode.Conflict, "A prepared content ID is already published.");
                if (Stale(plan) is { } stale) return FailBatch(ErrorCode.ContentInvalid, stale);
            }
            var parser = _chartParser;
            var retained=_retained.ToArray();var owned=retained.Where(x=>x.Snapshot.Content.Namespace==context.PluginId).ToArray();
            if(owned.Length+count>MaximumOwnerItems||retained.Length+count>MaximumItems)
                return FailBatch(ErrorCode.QuotaExceeded,"Retained content count exceeds the provider or process budget.");
            long bytesAdded=0,ownedBytes=owned.Sum(x=>x.Bytes),totalBytes=retained.Sum(x=>x.Bytes);
            for(var i=0;i<count;i++)
            {
                token.ThrowIfCancellationRequested();
                if(_disposed||!gate.Active)return FailBatch(ErrorCode.ScopeExpired,"Provider ended during validation.");
                var asset = prepared?.Assets[i] ?? ReadAsset(_files, plan.Owner, copied[i], token);
                object payload = asset.Payload is ValidatedChartJson chart
                    ? parser!.Parse(chart, token) : asset.Payload;
                var decoded = asset.Bytes;
                entries[i].ContentDigest = asset.Digest;
                entries[i].Payload=payload;entries[i].Bytes=decoded;bytesAdded=checked(bytesAdded+decoded);
                if(payload is IDisposable)pending.Add(entries[i]);
                if(ownedBytes+bytesAdded>MaximumOwnerBytes||totalBytes+bytesAdded>MaximumBytes)
                    return FailBatch(ErrorCode.QuotaExceeded,"Retained content bytes exceed the provider or process budget.");
            }
            var revision=checked(_revision+1);
            for(var i=0;i<count;i++)
            {
                var request=copied[i];
                entries[i].Snapshot=new(new(context.PluginId,request.Id),request.Kind,request.Format,request.FormatVersion,revision,
                    request.Kind==LocalContentKind.Chart,Array.AsReadOnly(request.Dependencies!.Select(x=>x.Content).ToArray()));
                entries[i].Group=entries;
            }
            var registration=new BatchRegistration(this,entries,revision,single);
            ownedRegistration=registration;
            // Own may invoke caller code or immediately dispose an expired scope. Nothing is published yet.
            if(single)context.Own<ILocalContentRegistration>(registration.SingleRegistration!);
            else context.Own<ILocalContentBatchRegistration>(registration);
            token.ThrowIfCancellationRequested();
            if(_disposed||!gate.Active||registration.Disposed)
                return FailBatch(ErrorCode.ScopeExpired,"Provider ended before publication.");
            if (Stale(plan) is { } changed) return FailBatch(ErrorCode.ContentInvalid, changed);
            // Prepare every allocating operation before the no-callback publication block.
            var published=new Dictionary<LocalContentId,Entry>(_published);
            var allRetained=new HashSet<Entry>(_retained);
            foreach(var entry in entries){published.Add(entry.Snapshot.Content,entry);allRetained.Add(entry);}
            var increments=entries.SelectMany(x=>x.Dependencies).GroupBy(x=>x).ToArray();
            foreach(var increment in increments)_=checked(increment.Key.References+increment.Count());
            foreach(var increment in increments)increment.Key.References+=increment.Count();
            foreach(var entry in entries)entry.Published=true;
            _retained=allRetained;_published=published;_revision=revision;
            committed=true;
            pending.Clear();
            return Result<BatchRegistration>.Ok(registration);
        }
        Result<BatchRegistration> result;
        try{result=Attempt();}
        catch(OperationCanceledException e){result=FailBatch(ErrorCode.Cancelled,e.Message);}
        catch(Exception e){result=FailBatch(ErrorCode.ContentInvalid,e.Message);}
        List<Exception>? failures=null;
        try
        {
            if(!committed)
            {
                try{ownedRegistration?.Dispose();}catch(Exception e){(failures??=new()).Add(e);}
                foreach(var entry in stagedEntries)
                {
                    entry.References=0;entry.Dependencies=Array.Empty<Entry>();entry.Group=null;
                    if(!pending.Contains(entry))entry.Payload=null;
                }
            }
            // Attempt every root and report every failure, retaining unconfirmed frees in quotas.
            foreach(var entry in pending)try{CleanupPayload(entry);}catch(Exception e){(failures??=new()).Add(e);}
        }
        finally{_busy=false;}
        return failures is null?result:FailBatch(result.Error?.Code??ErrorCode.InternalError,
            (result.Error?.Message??"Content registration failed.")+" Staged cleanup failed; unconfirmed resources remain retained: "+
            string.Join(" | ",failures.SelectMany(x=>x is AggregateException aggregate?(IEnumerable<Exception>)aggregate.Flatten().InnerExceptions:new[]{x}).Select(x=>x.Message)));
    }

    private void WithdrawBatch(Entry[] entries)
    {
        var published=entries.Where(x=>x.Published).ToArray();
        foreach(var entry in published)
        {
            entry.Published=false;
            if(_published.TryGetValue(entry.Snapshot.Content,out var current)&&ReferenceEquals(entry,current))
                _published.Remove(entry.Snapshot.Content);
        }
        List<Exception>? failures=null;
        foreach(var entry in published)try{Release(entry);}catch(Exception e){(failures??=new()).Add(e);}
        if(failures is not null)throw new AggregateException(failures);
    }
    private sealed class BatchView:ILocalContentBatchProviderService
    {
        private readonly LocalContentService _owner;private readonly IPluginContext _context;private readonly Gate _gate;
        internal BatchView(LocalContentService owner,IPluginContext context,Gate gate)=>(_owner,_context,_gate)=(owner,context,gate);
        public Result<ILocalContentBatchRegistration> RegisterBatch(IReadOnlyList<LocalContentRequest> requests,CancellationToken cancellationToken=default)
            =>_owner.RegisterBatch(_context,_gate,requests,cancellationToken);
        public Task<Result<ILocalContentBatchRegistration>> RegisterBatchAsync(IReadOnlyList<LocalContentRequest> requests,
            CancellationToken cancellationToken = default) => _owner.PrepareAsync(_context, _gate, requests, cancellationToken);
    }
    private sealed class BatchRegistration:ILocalContentBatchRegistration
    {
        private readonly LocalContentService _owner;private readonly Entry[] _entries;internal bool Disposed;
        internal BatchRegistration(LocalContentService owner,Entry[] entries,long revision,bool single)
        {(_owner,_entries,Revision)=(owner,entries,revision);Contents=Array.AsReadOnly(entries.Select(x=>x.Snapshot).ToArray());if(single)SingleRegistration=new Registration(this);}
        internal ILocalContentRegistration? SingleRegistration{get;}
        public long Revision{get;}
        public IReadOnlyList<LocalContentSnapshot> Contents{get;}
        public bool IsPublished=>!Disposed&&!_owner._disposed&&_entries.All(x=>x.Published);
        public void Dispose(){_owner._main.VerifyAccess();if(Disposed)return;Disposed=true;_owner.WithdrawBatch(_entries);}
    }
}

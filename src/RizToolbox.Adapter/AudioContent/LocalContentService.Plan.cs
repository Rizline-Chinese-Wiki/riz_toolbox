using RizToolbox.Sdk;

namespace RizToolbox.Adapter.AudioContent;

internal sealed partial class LocalContentService
{
    // Build one graph on the main thread for either path. Entries are not
    // published or retained until the owning scope accepts the whole batch.
    private sealed record BatchPlan(string Owner, LocalContentRequest[] Requests, Entry[] Entries,
        HashSet<Entry> External, object? ParserEpoch);

    private Result<BatchPlan> PlanBatch(string owner, IReadOnlyList<LocalContentRequest> requests, string capabilityId)
    {
        Result<BatchPlan> FailBatch(ErrorCode code, string message) =>
            Result<BatchPlan>.Fail(new(code, message, capabilityId));
        var count=requests?.Count??0;
        if(count is <1 or >MaximumOwnerItems)
            return FailBatch(ErrorCode.ContentInvalid,"A content batch must contain 1..32 entries.");
        // Index bounded inputs instead of trusting a caller's enumerator or mutable arrays.
        var copied=new LocalContentRequest[count];
        for(var i=0;i<count;i++)
        {
            var request=requests![i];
            if(request is null||!Id(request.Id)||request.File is null||!Enum.IsDefined(typeof(LocalContentKind),request.Kind))
                return FailBatch(ErrorCode.ContentInvalid,"Each entry requires a valid ID, kind and file.");
            var dependencyCount=request.Dependencies?.Count??0;
            if(dependencyCount is <0 or >16)return FailBatch(ErrorCode.ContentInvalid,"At most 16 dependencies are allowed per entry.");
            var dependencies=new LocalContentDependency[dependencyCount];
            for(var j=0;j<dependencyCount;j++)
            {
                var dependency=request.Dependencies![j];
                if(dependency is null||dependency.Content is null||!Id(dependency.Content.Namespace)||!Id(dependency.Content.Id)||dependency.MinimumFormatVersion<0)
                    return FailBatch(ErrorCode.ContentInvalid,"Invalid dependency declaration.");
                dependencies[j]=dependency with{Content=dependency.Content with{}};
            }
            copied[i]=request with{File=request.File with{},Dependencies=Array.AsReadOnly(dependencies)};
        }
        var parser=_chartParser;
        var staged=new Dictionary<LocalContentId,Entry>();
        foreach(var request in copied)
        {
            var id=new LocalContentId(owner,request.Id);
            if(_published.ContainsKey(id)||staged.ContainsKey(id))
                return FailBatch(ErrorCode.Conflict,"Duplicate published or in-batch content ID: "+request.Id);
            if(request.Kind==LocalContentKind.Chart&&parser is null)
                return FailBatch(ErrorCode.OperationUnsupported,"The build-specific chart parser is unavailable.");
            if (!(request.Kind switch
            {
                LocalContentKind.Chart => request.Format == "rizline.chart.json" && request.FormatVersion == 0,
                LocalContentKind.Audio => request.Format == "wav.pcm16" && request.FormatVersion is 1 or 2,
                LocalContentKind.Cover => request.Format == "png.rgba8" && request.FormatVersion == 1,
                _ => false
            }))
                return FailBatch(ErrorCode.ContentInvalid,"Unsupported content format/version.");
            var extension=request.Kind switch{LocalContentKind.Audio=>".wav",LocalContentKind.Cover=>".png",_=>".json"};
            if(!string.Equals(Path.GetExtension(request.File.RelativePath),extension,StringComparison.OrdinalIgnoreCase))
                return FailBatch(ErrorCode.ContentInvalid,"File extension differs from its content kind.");
            staged.Add(id,new Entry{Published=false,Snapshot=new(id,request.Kind,request.Format,request.FormatVersion,0,
                request.Kind==LocalContentKind.Chart,Array.AsReadOnly(request.Dependencies!.Select(x=>x.Content).ToArray()))});
        }
        var entries=copied.Select(x=>staged[new(owner,x.Id)]).ToArray();
        var external=new HashSet<Entry>();
        for(var i=0;i<copied.Length;i++)
        {
            var deps=new List<Entry>();
            foreach(var dependency in copied[i].Dependencies!)
            {
                Entry? found;
                var local=staged.TryGetValue(dependency.Content,out found);
                if(!local&&!_published.TryGetValue(dependency.Content,out found))
                    return FailBatch(ErrorCode.ContentInvalid,"A content dependency is missing.");
                var version=local?copied[Array.IndexOf(entries,found!)].FormatVersion:found!.Snapshot.FormatVersion;
                if(version<dependency.MinimumFormatVersion||deps.Contains(found!))
                    return FailBatch(ErrorCode.ContentInvalid,"A dependency version is incompatible or duplicated.");
                deps.Add(found!);if(!local)external.Add(found!);
            }
            entries[i].Dependencies=deps.ToArray();
        }
        var marks=new Dictionary<Entry,int>();
        bool Visit(Entry entry)
        {
            if(marks.TryGetValue(entry,out var mark))return mark==2;
            marks[entry]=1;
            foreach(var dependency in entry.Dependencies)
                if(Array.IndexOf(entries,dependency)>=0&&!Visit(dependency))return false;
            marks[entry]=2;return true;
        }
        if(entries.Any(x=>!Visit(x)))return FailBatch(ErrorCode.ContentInvalid,"Content dependency cycles are invalid.");
        if (_retained.Count + count > MaximumItems ||
            _retained.Count(x => x.Snapshot.Content.Namespace == owner) + count > MaximumOwnerItems)
            return FailBatch(ErrorCode.QuotaExceeded, "Retained content count exceeds the provider or process budget.");
        return Result<BatchPlan>.Ok(new(owner, copied, entries, external,
            copied.Any(x => x.Kind == LocalContentKind.Chart) ? _parserEpoch : null));
    }

    private string? Stale(BatchPlan plan)
    {
        if (plan.ParserEpoch is not null && !ReferenceEquals(plan.ParserEpoch, _parserEpoch))
            return "Chart parser changed during validation.";
        if (plan.External.Any(x => !x.Published ||
            !_published.TryGetValue(x.Snapshot.Content, out var current) || !ReferenceEquals(x, current)))
            return "A dependency was withdrawn during validation.";
        return null;
    }
}

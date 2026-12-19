using System.Security.Cryptography;
using System.Text.Json;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Mono.Cecil;

namespace RizToolbox.Community;

internal static class Inventory
{
    // be.789's BaseChainloader static constructor needs a live configuration path.
    // Reuse the four pinned attribute decoders directly without creating a runtime session.
    private sealed record Attributes(BepInPlugin Metadata, BepInDependency[] Dependencies,
        BepInIncompatibility[] Incompatibilities, BepInProcess[] Processes)
    {
        private static Func<TypeDefinition,TResult> Decoder<TAttribute,TResult>() =>
            (typeof(TAttribute).GetMethod("FromCecilType", System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static, [typeof(TypeDefinition)]) ??
                throw new MissingMethodException(typeof(TAttribute).Name,"FromCecilType"))
                .CreateDelegate<Func<TypeDefinition,TResult>>();

        private static readonly Func<TypeDefinition,BepInPlugin?> Plugin =
            Decoder<BepInPlugin,BepInPlugin?>();
        private static readonly Func<TypeDefinition,IEnumerable<BepInDependency>> Deps =
            Decoder<BepInDependency,IEnumerable<BepInDependency>>();
        private static readonly Func<TypeDefinition,IEnumerable<BepInIncompatibility>> Conflicts =
            Decoder<BepInIncompatibility,IEnumerable<BepInIncompatibility>>();
        private static readonly Func<TypeDefinition,List<BepInProcess>> Filters =
            Decoder<BepInProcess,List<BepInProcess>>();

        internal static Attributes? Read(TypeDefinition type)
        {
            if (type.IsAbstract || type.IsInterface) return null;
            var meta = Plugin(type);
            if (meta?.Version == null || string.IsNullOrEmpty(meta.GUID) || string.IsNullOrEmpty(meta.Name) ||
                meta.GUID.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-'))) return null;
            return new(meta, Deps(type).ToArray(), Conflicts(type).ToArray(), Filters(type).ToArray());
        }
    }

    private sealed record Entry(string Path, string Digest, Attributes Info, string[] Bindings, List<string> Issues)
    {
        public string Id => Info.Metadata.GUID;
        public IEnumerable<BepInDependency> Required => Info.Dependencies.Where(dep =>
            (dep.Flags & BepInDependency.DependencyFlags.HardDependency) != 0);
        public CommunityItem Item() => new(Path, Digest, Id, Info.Metadata.Name, Info.Metadata.Version.ToString(),
            Info.Dependencies.Select(dep=>dep.DependencyGUID +
                (dep.VersionRange==null ? "" : " " + dep.VersionRange) +
                ((dep.Flags & BepInDependency.DependencyFlags.HardDependency)==0 ? "（可选）" : "")).ToArray(),
            Issues.Distinct().ToArray(), Bindings);
    }

    public static byte[] Read(string root, IReadOnlyDictionary<string,byte[]> verified)
    {
        using var resolver=new VerifiedResolver(verified);
        string dir=Path.Combine(root,"plugins");
        var plugins=new List<Entry>();
        var items=new List<CommunityItem>();
        if (Directory.Exists(dir))
        {
            foreach (var path in Enumerate(dir).Order(StringComparer.Ordinal))
            {
                var relative=Path.GetRelativePath(dir,path).Replace('\\','/');
                string hash="";
                try
                {
                    using var stream = File.OpenRead(path);
                    if (stream.Length is <= 0 or > 32*1024*1024)
                        throw new InvalidDataException("文件为空或超过 32 MiB");
                    hash=Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                    stream.Position=0;
                    var discovered=Inspect(stream,relative,hash,resolver);
                    if (discovered.Count==0) Unknown("无可识别的 IL2CPP BasePlugin 入口");
                    else plugins.AddRange(discovered);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    Unknown(error is InvalidDataException ? error.Message : $"无法读取托管插件（{error.GetBaseException().GetType().Name}）");
                }
                void Unknown(string hint) => items.Add(new(relative,hash,null,Path.GetFileName(relative),null,[],[hint],[]));
            }
        }

        if (plugins.Count > 4096) throw new InvalidDataException("目录声明的入口超过 4096 个，请先整理。");
        Resolve(plugins);
        items.AddRange(plugins.Select(p=>p.Item()));
        return JsonSerializer.SerializeToUtf8Bytes(new CommunityReport(CommunityCatalog.Version,
            items.OrderBy(i=>i.File,StringComparer.Ordinal).ThenBy(i=>i.Id,StringComparer.Ordinal).ToArray()));
    }

    private static IEnumerable<string> Enumerate(string root)
    {
        var stack=new Stack<DirectoryInfo>();
        stack.Push(new(root));
        int entries=0;
        while (stack.TryPop(out var d))
        {
            CommunityCatalog.Ordinary(d);
            foreach (var f in d.EnumerateFileSystemInfos())
            {
                if (++entries>4096) throw new InvalidDataException("插件目录超过 4096 个项目，请先整理后再检查。");
                CommunityCatalog.Ordinary(f);
                if (f is DirectoryInfo folder)
                {
                    if (d.FullName==root && folder.Name.Equals("RizToolbox",StringComparison.OrdinalIgnoreCase)) continue;
                    stack.Push(folder);
                }
                else if (f.Extension.Equals(".dll",StringComparison.OrdinalIgnoreCase)) yield return f.FullName;
            }
        }
    }

    // Do not let Cecil search any extra disk locations supplied by a mod. This
    // limits offline recognition to direct BasePlugin entries in one assembly.
    private sealed class VerifiedResolver(IReadOnlyDictionary<string,byte[]> verified) : IAssemblyResolver
    {
        private readonly Dictionary<string,AssemblyDefinition> _cache = new(StringComparer.Ordinal);
        public AssemblyDefinition Resolve(AssemblyNameReference name)
        {
            if (!_cache.TryGetValue(name.Name,out var known))
            {
                var parameters = new ReaderParameters { AssemblyResolver = this };
                // Cecil resolves the attribute base chain through the runtime facade.
                // Only use the application's framework files, never a plugin's search path.
                if (verified.TryGetValue(name.Name, out var data))
                    known = AssemblyDefinition.ReadAssembly(new MemoryStream(data, writable:false), parameters);
                else if (name.Name is "System.Runtime" or "System.Private.CoreLib" or "netstandard" or "mscorlib")
                    known = AssemblyDefinition.ReadAssembly(Path.Combine(
                        System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(),
                        name.Name + ".dll"), parameters);
                else throw new AssemblyResolutionException(name);
                _cache.Add(name.Name,known);
            }
            return known;
        }
        public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)=>Resolve(name);
        public void Dispose() { foreach (var assembly in _cache.Values) assembly.Dispose(); }
    }

    private static List<Entry> Inspect(Stream source,string path,string sha,VerifiedResolver resolver)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(source, new ReaderParameters { AssemblyResolver=resolver });
        var module = assembly.MainModule;
        var references = module.AssemblyReferences;
        var game = references.Where(r=>r.Name.StartsWith("UnityEngine", StringComparison.Ordinal) ||
            r.Name.StartsWith("Il2Cpp",StringComparison.Ordinal) ||
            r.Name.StartsWith("Assembly-CSharp",StringComparison.Ordinal)).Select(r=>r.Name)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var identified = new List<Entry>();
        foreach (var type in module.Types.Where(t=>t.BaseType?.FullName==typeof(BasePlugin).FullName &&
            t.BaseType?.Scope.Name=="BepInEx.Unity.IL2CPP"))
        {
            var plugin=Attributes.Read(type);
            if (plugin==null) continue;
            if (plugin.Metadata.GUID.Length > 256 || plugin.Metadata.Name.Length > 512 ||
                plugin.Dependencies.Length + plugin.Incompatibilities.Length + plugin.Processes.Length > 512)
                throw new InvalidDataException("插件声明过长");
            if (identified.Count >= 256) throw new InvalidDataException("单个程序集声明过多入口");
            var problems=new List<string>();
            if (references.Any(r=>r.Name is "BepInEx.Core" or "BepInEx.Unity.IL2CPP" && r.Version!=new Version(6,0,0,0)))
                problems.Add("插件引用的 BepInEx 版本不匹配");
            if (plugin.Processes.Any() && !plugin.Processes.Any(p=>
                p.ProcessName.Equals("Rizline",StringComparison.OrdinalIgnoreCase) ||
                p.ProcessName.Equals("Rizline.exe",StringComparison.OrdinalIgnoreCase)))
                problems.Add("插件不适用于 Rizline.exe");
            if (module.Architecture is not (TargetArchitecture.I386 or TargetArchitecture.AMD64) ||
                (module.Attributes & ModuleAttributes.Required32Bit) != 0)
                problems.Add("不适用于 Windows x64");
            if (type.HasGenericParameters || !type.Methods.Any(m=>m.IsConstructor && m.IsPublic &&
                !m.IsStatic && !m.HasParameters)) problems.Add("缺少公开的无参入口");
            identified.Add(new(path,sha,plugin,game,problems));
        }
        return identified;
    }

    private static void Resolve(List<Entry> entries)
    {
        var found=entries.ToLookup(e=>e.Id,StringComparer.Ordinal);
        foreach (var item in entries)
        {
            if (found[item.Id].Count()>1) item.Issues.Add("重复的插件 ID");
            foreach (var conflict in item.Info.Incompatibilities)
                if (found.Contains(conflict.IncompatibilityGUID)) item.Issues.Add("声明冲突 " + conflict.IncompatibilityGUID);
            foreach (var required in item.Required)
            {
                var matches=found[required.DependencyGUID];
                if (!matches.Any()) item.Issues.Add("缺少依赖 " + required.DependencyGUID);
                else if (matches.Count()>1) item.Issues.Add("依赖 ID 重复 " + required.DependencyGUID);
                else if (required.VersionRange != null && !required.VersionRange.IsSatisfied(matches.Single().Info.Metadata.Version))
                    item.Issues.Add($"依赖版本不符 {required.DependencyGUID} {required.VersionRange}");
            }
        }
        // Only report problems, never invent a load order or execute a plugin. Independent
        // entries remain visible when a different dependency chain is missing or circular.
        var ready = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            int start=ready.Count;
            foreach (var item in entries)
                if (item.Issues.Count==0 && item.Required.All(d=>ready.Contains(d.DependencyGUID))) ready.Add(item.Id);
            if (start==ready.Count) break;
        }
        foreach (var item in entries.Where(x=>x.Issues.Count==0 && !ready.Contains(x.Id)))
            item.Issues.Add("依赖不可用或形成循环 " + string.Join("、",item.Required.Select(x=>x.DependencyGUID).Where(d=>!ready.Contains(d))));
    }
}

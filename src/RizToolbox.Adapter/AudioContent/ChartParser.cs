using RizToolbox.Runtime;
using A=RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.AudioContent;

internal interface IParsedLocalChart:IDisposable { ValidatedChartJson Source{get;} }
internal interface ILocalChartParser { IParsedLocalChart Parse(byte[] bytes,CancellationToken token); }
internal sealed class NativeChartParser:ILocalChartParser
{
    private readonly NativeRuntime _api;
    private IntPtr _chart, _fromJson;
    internal NativeChartParser(NativeRuntime api) => _api = api;

    private void ResolveOriginalParser()
    {
        if (_fromJson != IntPtr.Zero) return;
        if (!LocalContentBuild.MatchesImage())
            throw new UnsupportedSignatureException("LOCAL chart parsing requires the verified Steam 27110683 image.");
        var chart = _api.Class("Assembly-CSharp.dll", "InLevel", "Chart");
        _api.RequireInstanceFieldLayout(chart, "fileVersion", "System.Int32", 0x10);
        _api.RequireInstanceFieldLayout(chart, "bPM", "System.Single", 0x30);
        _api.RequireInstanceFieldLayout(chart, "lines", "System.Collections.Generic.List<InLevel.Line>", 0x40);
        var json = _api.Class("UnityEngine.JSONSerializeModule.dll", "UnityEngine", "JsonUtility");
        var method = _api.InspectDeclaredStaticMethod(json, "FromJson", new[] { "System.String", "System.Type" },
            "System.Object", GetModuleHandle("GameAssembly.dll"));
        if (method.Entry?.Rva != 0x1580460 || method.GenericMethod || method.InflatedMethod)
            throw new UnsupportedSignatureException("JsonUtility.FromJson does not match the verified chart parser.");
        _chart = chart;
        _fromJson = method.MethodInfo;
    }

    [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string name);

    public IParsedLocalChart Parse(byte[] bytes,CancellationToken token)
    {
        var source=ChartJsonValidator.Validate(bytes,token);token.ThrowIfCancellationRequested();var chart=Instantiate(source);
        if(token.IsCancellationRequested){chart.Dispose();token.ThrowIfCancellationRequested();}return chart;
    }
    internal ParsedNativeChart Instantiate(ValidatedChartJson source)
    {
        ResolveOriginalParser();
        var pointer=_api.Invoke(_fromJson,IntPtr.Zero,_api.Str(source.Json),A.Ref(_api.Type(_chart)));var root=_api.Root(pointer);
        try
        {
            if(!_api.ExactHookReceiverMatches(root.Target,_chart)||_api.Read<int>(root.Target,"fileVersion")!=0||Math.Abs(_api.Read<float>(root.Target,"bPM")-source.Bpm)>.0001f)
                throw new InvalidDataException("Native chart parser returned an incompatible type, version or BPM.");
            var lines=_api.Read<IntPtr>(root.Target,"lines");if(lines==IntPtr.Zero||_api.Unbox<int>(_api.Call(lines,"get_Count"))!=source.Lines)throw new InvalidDataException("Native chart parser did not preserve validated line geometry.");
            return new ParsedNativeChart(_api,root,source);
        }
        catch{root.Dispose();throw;}
    }
}
internal sealed class ParsedNativeChart:IParsedLocalChart
{
    private readonly NativeRuntime _api;private NativeRuntime.RootHandle? _root;public ValidatedChartJson Source{get;}
    internal IntPtr Pointer=>_root?.Target??throw new ObjectDisposedException(nameof(ParsedNativeChart));
    internal ParsedNativeChart(NativeRuntime api,NativeRuntime.RootHandle root,ValidatedChartJson source){_api=api;_root=root;Source=source;}
    internal NativeRuntime.RootHandle Retain()=>_api.Root(Pointer);
    public void Dispose(){_root?.Dispose();_root=null;}
}

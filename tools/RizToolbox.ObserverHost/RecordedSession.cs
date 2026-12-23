using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RizToolbox.Adapter;
using RizToolbox.Core;
using RizToolbox.Sdk;

namespace RizToolbox.Creator.ObserverHost;

internal static partial class Program
{
    // Only the three public observations enter the plugin event bus. Do not
    // expose diagnostic messages, exceptions or arbitrary context to plugins.
    private sealed partial class RecordedSession
    {
        private readonly List<object> _items = [];
        private readonly HashSet<string> _runs = new(StringComparer.Ordinal);
        private RunStarted? _pending;
        private string? _scene, _session;
        private long _revision, _generation;
        internal int Starts => _runs.Count;
        internal int Results { get; private set; }
        internal int Count { get; private set; }
        private readonly DirectoryInfo _directory;
        private readonly string _id, _banner;
        private bool _recognized;
        private long _sequence;

        private RecordedSession(string path)
        {
            _directory = new DirectoryInfo(Path.GetFullPath(path));
            CheckDirectory();
            using var header = JsonDocument.Parse(ReadText(new(Path.Combine(_directory.FullName, "session.json")), 65536));
            _id = Header(header.RootElement);
            _banner = $"RizToolbox 0.4.0 starting; adapter profile {SdkCapabilityGuide.Target}; diagnostic session {_id}.";
        }

        private void CheckDirectory()
        {
            for (var current = _directory; current != null; current = current.Parent)
            {
                current.Refresh();
                CheckFile(current);
            }
        }

        private List<FileInfo> Parts()
        {
            var parts = _directory.EnumerateFiles("events-*.jsonl").Take(5).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
            Check(parts.Count is >= 1 and <= 4, "Expected one to four event files.");
            return parts;
        }

        // Validate the entire saved session before loading any plugins.
        internal static RecordedSession Read(string path)
        {
            var record = new RecordedSession(path);
            var parts = record.Parts();
            for (int i = 0; i < parts.Count; ++i)
            {
                Check(parts[i].Name == $"events-{i+1:D6}.jsonl", "Missing initial or intermediate event file.");
                var text = ReadText(parts[i], 1048576);
                Check(text.EndsWith('\n'), "Incomplete event file. Use a completed recording.");
                record.Accept(text);
            }
            Check(record._recognized && record.Starts != 0, "No recorded start from this Steam 27110683 session.");
            return record;
        }

        private void Accept(string text)
        {
            using var reader = new StringReader(text);
            while (reader.ReadLine() is { } line)
            {
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                var next = e.GetProperty("sequence").GetInt64();
                Check(Header(e) == _id && next > _sequence, "Mixed sessions or repeated event sequence.");
                _sequence = next;
                var key = e.GetProperty("eventCode").GetString();
                if (key == "log" && e.GetProperty("message").GetString() == _banner)
                {
                    Check(!_recognized, "Duplicate session header.");
                    _recognized = true;
                }
                if (key != GameExtensionPoints.SceneChanged.Id && key != GameExtensionPoints.RunStarted.Id &&
                    key != GameExtensionPoints.RunFinished.Id) continue;
                Check(_recognized, "Missing the matching 0.4.0 Steam 27110683 startup event.");
                Add(key!, e);
                Count++;
            }
        }

        private static string Header(JsonElement data)
        {
            string id = data.GetProperty("sessionId").GetString() ?? "";
            Check(data.GetProperty("schemaVersion").GetInt32() == 1 && id.Length is > 0 and <= 128,
                "Unsupported diagnostic session.");
            return id;
        }

        private static void CheckFile(FileSystemInfo file)
        {
            Check(file.Exists && file.LinkTarget == null && (file.Attributes & FileAttributes.ReparsePoint) == 0,
                "Expected an ordinary, unlinked session directory and files.");
        }

        private static string ReadText(FileInfo file, int limit)
        {
            CheckFile(file);
            using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
            Check(stream.Length > 0 && stream.Length <= limit, "Empty or oversized session file.");
            byte[] data = new byte[(int)stream.Length];
            stream.ReadExactly(data);
            Check(stream.ReadByte() == -1, "Session changed during inspection.");
            return new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF');
        }

        // The 0.4.0 diagnostic writer records SDK record text inside JSONL.
        // Match the complete known layout; a new layout needs a new reader.
        private const string Identity = @"SessionId = (?<session>[0-9a-f]{32}), Revision = (?<revision>[0-9]+), SceneGeneration = (?<generation>[0-9]+)";
        private const string Chart = @"RunId = (?<run>(?:[0-9a-f]{32})?), ChartId = (?<chart>[^,{}\r\n]*), ";
        private static readonly Regex Scene = Layout(@"GameSceneChanged \{ PreviousScene = (?<previous>[^,{}\r\n]*), Scene = (?<scene>[^,{}\r\n]+), " + Identity + @" \}");
        private static readonly Regex Start = Layout(@"RunStarted \{ " + Chart + Identity + @" \}");
        private static readonly Regex End = Layout(@"RunFinished \{ " + Chart +
            @"Score = (?<score>-?[0-9]+), RawCompletion = (?<raw>[-+0-9.Ee,]+), Perfect = (?<perfect>[0-9]+), MaxPerfect = (?<max>[0-9]+), Bad = (?<bad>[0-9]+), Miss = (?<miss>[0-9]+), " +
            @"Crashed = (?<crash>True|False), Skipped = (?<skip>True|False), " + Identity +
            @", Timing = (?:ResultTiming \{ Fast = (?<fast>[0-9]+), Late = (?<late>[0-9]+) \})?, AssociatedWithObservedStart = (?<associated>True|False), EndReason = (?<reason>[A-Za-z]+) \}");

        private static Regex Layout(string body) => new(@"\A" + body + @"\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        private void Add(string key, JsonElement e)
        {
            var context = e.GetProperty("context");
            var message = e.GetProperty("message").GetString() ?? "";
            var prefix = $"Observed game event {key}: ";
            Check(message.StartsWith(prefix, StringComparison.Ordinal) && message.Length <= 2048 && !message.Any(char.IsControl),
                "Unexpected event message.");
            var layout = key == GameExtensionPoints.SceneChanged.Id ? Scene : key == GameExtensionPoints.RunStarted.Id ? Start : End;
            var match = layout.Match(message[prefix.Length..]);
            Check(match.Success, "Unsupported or truncated event layout for " + key);
            string Field(string name) => match.Groups[name].Value;
            int Counter(string name) => int.Parse(Field(name), CultureInfo.InvariantCulture);
            var session = Field("session");
            _session ??= session;
            long revision = long.Parse(Field("revision"), CultureInfo.InvariantCulture);
            long generation = long.Parse(Field("generation"), CultureInfo.InvariantCulture);
            Check(session == _session && revision > _revision && generation == context.GetProperty("sceneGeneration").GetInt64(),
                "Mismatched game session, revision or scene generation.");
            _revision = revision;
            string? run = Field("run") is { Length: > 0 } value ? value : null;
            string? chart = Field("chart") is { Length: > 0 } id ? id : null;
            Check((context.TryGetProperty("runId", out var owner) ? owner.GetString() : null) == run, "Run context mismatch.");
            if (layout == Scene)
            {
                var prior = Field("previous");
                // GameEventState.Scene establishes generation 1 without an event.
                // Revisions may skip for other observations, scene changes may not.
                Check(prior != Field("scene") && generation >= 2 &&
                    (_scene == null || _scene == prior && generation == _generation + 1), "Broken scene sequence.");
                _generation = generation;
                _scene = Field("scene");
                _items.Add(new GameSceneChanged(prior, _scene) { SessionId = session, Revision = revision, SceneGeneration = generation });
                return;
            }
            Check(_scene != null && generation == _generation, "Missing scene before run observation.");
            if (layout == Start)
            {
                Check(run != null && _runs.Add(run), "Missing or duplicate run ID.");
                _pending = new RunStarted(run!, chart) { SessionId = session, Revision = revision, SceneGeneration = generation };
                _items.Add(_pending);
                return;
            }

            bool linked = bool.Parse(Field("associated"));
            Check(linked ? run != null && _pending?.RunId == run &&
                    (_pending.ChartId == null || chart == null || _pending.ChartId == chart) : run == null,
                "Result association differs from its recorded start.");
            double raw = double.Parse(Field("raw").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);
            bool crashed = bool.Parse(Field("crash")), skipped = bool.Parse(Field("skip"));
            var reason = GameEventState.CapturedEndReason(crashed, skipped);
            Check(double.IsFinite(raw) && Field("reason") == reason.ToString(), "Invalid result values or end reason.");
            _items.Add(new RunFinished(run, chart, long.Parse(Field("score"), CultureInfo.InvariantCulture), raw,
                Counter("perfect"), Counter("max"), Counter("bad"), Counter("miss"), crashed, skipped)
            {
                SessionId = session, Revision = revision, SceneGeneration = generation,
                Timing = match.Groups["fast"].Success ? new ResultTiming(Counter("fast"), Counter("late")) : null,
                AssociatedWithObservedStart = linked, EndReason = reason
            });
            if (linked) _pending = null;
            Results++;
        }

        private static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException("Replay: " + message);
        }

        internal Snapshots Initial() => new(_session!, ((GameSceneChanged)_items[0]).PreviousScene);

        internal void Play(Snapshots state, EventHub events, ResultPreview? preview)
        {
            Dispatch(state, events, preview);
            while (_following && !_stop.WaitHandle.WaitOne(350))
            {
                Poll();
                Dispatch(state, events, preview);
            }
        }

        private void Dispatch(Snapshots state, EventHub events, ResultPreview? preview)
        {
            foreach (var e in _items)
            {
                switch (e)
                {
                    case GameSceneChanged change:
                        state.Current = new(change.Scene, null, null, false)
                            { SessionId = change.SessionId, Revision = change.Revision, SceneGeneration = change.SceneGeneration };
                        events.Publish(change);
                        break;
                    case RunStarted start:
                        state.Current = new(state.Current.Scene, start.RunId, start.ChartId, true)
                            { SessionId = start.SessionId, Revision = start.Revision, SceneGeneration = start.SceneGeneration };
                        events.Publish(start);
                        break;
                    case RunFinished end:
                        state.Current = new(state.Current.Scene, end.RunId, end.ChartId, false)
                            { SessionId = end.SessionId, Revision = end.Revision, SceneGeneration = end.SceneGeneration };
                        events.Publish(end);
                        preview?.Show(end);
                        break;
                }
            }
            _items.Clear();
        }
    }
}

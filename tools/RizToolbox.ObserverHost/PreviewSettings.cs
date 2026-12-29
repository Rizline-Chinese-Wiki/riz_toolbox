using RizToolbox.Adapter.UiInput;
using RizToolbox.Core;
using RizToolbox.Sdk;

namespace RizToolbox.Creator.ObserverHost;

internal static partial class Program
{
    private sealed partial class ResultPreview
    {
        private readonly List<(CancellationToken Lifetime, IInstalledModService View)> _modViews = [];
        private InstalledModManager _settings = null!;

        // Only the SDK preview gets this capability. Its PluginHost owns a new
        // sdk-data folder inside the temporary session, never the Player profile.
        internal void RegisterSettings(CapabilityRegistry caps, PluginHost host)
        {
            _settings = new(host);
            caps.RegisterScoped<IInstalledModService>(ModManagementCapabilityIds.Installed, context =>
            {
                var view = _settings.ForPlugin(context);
                _modViews.Add((((IScopedPluginContext)context).Lifetime, view));
                return view;
            });
        }

        // The normal Installed page can inspect every mod through one active view.
        // A short-lived scene or child scope must not hide the root registration.
        private static IEnumerable<ModSettingSnapshot> Rows(IInstalledModService? service)
        {
            if (service is null) yield break;
            var installed = service.Read();
            if (!installed.Success) throw new InvalidOperationException($"Cannot read preview mods. {installed.Error!.KnownCode}");
            foreach (var mod in installed.Value!)
            {
                var rows = service.ReadSettings(mod);
                if (!rows.Success) throw new InvalidOperationException($"Cannot read preview settings. {rows.Error!.KnownCode}");
                foreach (var row in rows.Value!) yield return row;
            }
        }

        internal void ShowSettings(string? requested)
        {
            var service = _modViews.FirstOrDefault(item => !item.Lifetime.IsCancellationRequested).View;
            var rows = requested is null ? Rows(service) : ApplySettings(service, requested);
            foreach (var row in rows)
            {
                var display = SettingValue(row);
                if (row is ModChoiceSnapshot choice)
                    display += " [" + string.Join(", ", choice.Items.Select(x => $"{x.Id} ({x.Label})")) + "]";
                Console.WriteLine($"[settings] {row.PluginId}/{row.Id}={display} | {row.Label}");
            }
        }

        private static string SettingValue(ModSettingSnapshot row) => row switch
        {
            ModToggleSnapshot toggle => toggle.Value ? "true" : "false",
            ModChoiceSnapshot choice => choice.Value,
            _ => throw new NotSupportedException("Unknown setting type.")
        };

        private ModSettingSnapshot[] ApplySettings(IInstalledModService? service, string requested)
        {
            var entries = requested.Split(',', 17);
            if (entries.Length > 16) throw new ArgumentException("Preview accepts at most 16 settings.");
            var rows = Rows(service).ToArray();
            var changes = new List<(ModSettingSnapshot Row, string Value)>();
            // Resolve every option before allowing the first confirmation.
            foreach (var entry in entries)
            {
                if (entry.Split('=') is not [var key, var value])
                    throw new ArgumentException("Expected --setting mod.id/key=value.");
                var row = rows.SingleOrDefault(r => $"{r.PluginId}/{r.Id}".Equals(key, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"Unknown preview setting at position {changes.Count + 1}. Check the ID and riz.mods.installed.");
                if (changes.Any(item => item.Row.RegistrationId == row.RegistrationId))
                    throw new ArgumentException("Duplicate preview setting.");
                if (row is ModToggleSnapshot && value is not ("true" or "false"))
                    throw new ArgumentException($"Use true or false for {key}.");
                if (row is ModChoiceSnapshot choice && !choice.Items.Any(option => option.Id == value))
                    throw new ArgumentException($"Use an exact option ID for {key}: {string.Join(", ", choice.Items.Select(o => o.Id))}.");
                changes.Add((row, value));
            }

            // A callback may withdraw and re-register a key. Never transfer a confirmation to its replacement.
            ModSettingSnapshot Current(ModSettingSnapshot original) =>
                rows.SingleOrDefault(row => row.RegistrationId == original.RegistrationId)
                ?? throw new InvalidOperationException($"Preview setting changed: {original.PluginId}/{original.Id}.");
            foreach (var (original, value) in changes)
            {
                var row = Current(original);
                if (SettingValue(row) == value) continue;
                switch (row)
                {
                    case ModToggleSnapshot toggle:
                        Change(() => service!.RequestToggleAsync(toggle));
                        break;
                    case ModChoiceSnapshot choice:
                        Change(() => service!.RequestChoiceAsync(choice, value));
                        break;
                }
                rows = Rows(service).ToArray();
            }
            foreach (var (original, value) in changes)
                if (SettingValue(Current(original)) != value)
                    throw new InvalidOperationException($"Preview setting did not persist: {original.PluginId}/{original.Id}.");
            return rows;
        }

        // Run the same version check, configuration save and receipt as Player.
        // Only the requested setting can consume a simulated confirmation.
        private void Change<T>(Func<Task<OperationResult<T>>> request)
        {
            Task<OperationResult<T>> pending;
            _backend.AllowSetting = true;
            try { pending = request(); }
            finally { _backend.AllowSetting = false; }
            _ui.Tick();
            _settings.Pump();
            if (!pending.IsCompletedSuccessfully || _backend.Choice != null)
                throw new InvalidOperationException("Preview setting did not finish.");
            if (!pending.Result.Success)
                throw new InvalidOperationException($"Cannot preview setting. {pending.Result.Error!.KnownCode}");
        }

        private sealed partial class TextBackend
        {
            internal bool AllowSetting;
            internal SettingDialog? Choice;

            public IStockChoiceWindow OpenChoice(UiChoicePrompt prompt)
            {
                if (!AllowSetting || Choice != null || prompt.Id != "setting-confirm")
                    throw new NotSupportedException("Only the requested preview setting is interactive.");
                AllowSetting = false;
                return Choice = new(this, prompt);
            }

            internal sealed class SettingDialog(TextBackend owner, UiChoicePrompt prompt) : IStockChoiceWindow
            {
                public UiChoicePrompt ReadPrompt() => prompt;
                public UiChoiceAnswer? Submitted => UiChoiceAnswer.Confirm;
                public bool Alive => owner.Choice == this;
                public bool HitTest(UiPoint screen) => false;
                public UiViewport Viewport => throw new NotSupportedException();
                public void Layout(UiLayout layout) => throw new NotSupportedException();
                public IUiNativeControl Add(UiControlKind kind, UiControlDefinition definition, int limit) =>
                    throw new NotSupportedException();
                public void Focus() { }
                public Result Dismiss() => Result.Ok();
                public void Dispose() { if (Alive) owner.Choice = null; }
            }
        }
    }
}

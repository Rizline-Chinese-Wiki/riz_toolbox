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
            if (!installed.Success) throw new InvalidOperationException(installed.Error!.Message);
            foreach (var mod in installed.Value!)
            {
                var rows = service.ReadSettings(mod);
                if (!rows.Success) throw new InvalidOperationException(rows.Error!.Message);
                foreach (var row in rows.Value!) yield return row;
            }
        }

        internal void ShowSettings(string? requested)
        {
            var service = _modViews.FirstOrDefault(item => !item.Lifetime.IsCancellationRequested).View;
            if (requested != null)
            {
                if (requested.Split('=') is not [var key, var value])
                    throw new ArgumentException("Expected --setting mod.id/key=value.");
                var row = Rows(service).SingleOrDefault(r => $"{r.PluginId}/{r.Id}".Equals(key, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"Unknown preview setting {key}. Check the ID and riz.mods.installed.");
                switch (row)
                {
                    case ModToggleSnapshot toggle:
                        if (value is not ("true" or "false"))
                            throw new ArgumentException($"Use true or false for {key}.");
                        if (toggle.Value != (value == "true")) Change(() => service!.RequestToggleAsync(toggle));
                        break;
                    case ModChoiceSnapshot choice:
                        if (!choice.Items.Any(option => option.Id == value))
                            throw new ArgumentException($"Use an exact option ID for {key}: {string.Join(", ", choice.Items.Select(o => o.Id))}.");
                        if (choice.Value != value) Change(() => service!.RequestChoiceAsync(choice, value));
                        break;
                    default: throw new NotSupportedException("Unknown setting type.");
                }
            }

            foreach (var row in Rows(service))
            {
                var display = row switch
                {
                    ModToggleSnapshot toggle => toggle.Value ? "true" : "false",
                    ModChoiceSnapshot choice => choice.Value + " [" +
                        string.Join(", ", choice.Items.Select(x => $"{x.Id} ({x.Label})")) + "]",
                    _ => throw new NotSupportedException("Unknown setting type.")
                };
                Console.WriteLine($"[settings] {row.PluginId}/{row.Id}={display} | {row.Label}");
            }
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
                throw new InvalidOperationException($"Cannot preview setting. {pending.Result.Error!.Message}");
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
